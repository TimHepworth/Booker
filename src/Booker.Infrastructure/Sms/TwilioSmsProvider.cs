using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Booker.Application.Notifications;
using Microsoft.Extensions.Options;

namespace Booker.Infrastructure.Sms;

/// <summary>
/// Twilio settings, from configuration or environment secrets only (Sms__Twilio__AccountSid and so on), never source
/// control. Twilio is used when an account sid and auth token are set; otherwise development uses an in-memory provider.
/// </summary>
public sealed class TwilioOptions
{
    public const string Section = "Sms:Twilio";

    public string? AccountSid { get; set; }

    public string? AuthToken { get; set; }

    /// <summary>The Twilio number messages come from when the business has no alphanumeric sender id.</summary>
    public string? FromNumber { get; set; }

    /// <summary>Optional Messaging Service: Twilio then picks the sender, and handles opt-out keywords for it.</summary>
    public string? MessagingServiceSid { get; set; }

    public Uri BaseUrl { get; set; } = new("https://api.twilio.com/");

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AccountSid) && !string.IsNullOrWhiteSpace(AuthToken);
}

/// <summary>
/// The Twilio Programmable Messaging adapter (spec §27): submits a message, reads its status and billed segments,
/// and verifies status callbacks with the X-Twilio-Signature HMAC. Smart encoding is off, so the text Twilio sends
/// is exactly the text the segment calculator priced. Logs never contain the number or the text.
/// </summary>
public sealed class TwilioSmsProvider(HttpClient http, IOptions<TwilioOptions> options) : ISmsProvider
{
    public const string Code = "Twilio";

    /// <summary>Twilio's "recipient has opted out" (replied STOP).</summary>
    public const string OptedOutError = "21610";

    private readonly TwilioOptions settings = options.Value;

    public string ProviderCode => Code;

    public async Task<SmsSubmitResult> SubmitAsync(SmsSubmitRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var form = new List<KeyValuePair<string, string>>
        {
            new("To", request.To),
            new("Body", request.Body),
            new("SmartEncoded", "false"),
        };
        var from = string.IsNullOrWhiteSpace(request.From) ? null : request.From;
        if (!string.IsNullOrWhiteSpace(settings.MessagingServiceSid))
        {
            form.Add(new("MessagingServiceSid", settings.MessagingServiceSid));
        }
        else
        {
            from ??= settings.FromNumber ?? throw new SmsProviderUnavailableException("Sms:Twilio:FromNumber is not configured.");
        }

        if (from is not null)
        {
            form.Add(new("From", from));
        }

        if (request.StatusCallback is not null)
        {
            form.Add(new("StatusCallback", request.StatusCallback.ToString()));
        }

        using var message = NewRequest(HttpMethod.Post, $"Messages.json");
        message.Content = new FormUrlEncodedContent(form);
        using var response = await SendAsync(message, cancellationToken).ConfigureAwait(false);
        using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var root = json.RootElement;

        if (response.IsSuccessStatusCode)
        {
            return new SmsSubmitResult(true, Text(root, "sid"), null);
        }

        // 4xx with a Twilio error code is a refusal for good (invalid number, unsubscribed, unsupported region...).
        var errorCode = root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number
            ? code.GetInt32().ToString(CultureInfo.InvariantCulture)
            : ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        return new SmsSubmitResult(false, null, errorCode, errorCode == OptedOutError);
    }

    public async Task<SmsStatusResult> GetStatusAsync(string providerMessageId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMessageId);
        using var message = NewRequest(HttpMethod.Get, $"Messages/{Uri.EscapeDataString(providerMessageId)}.json");
        using var response = await SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new SmsProviderUnavailableException($"Twilio did not return the message ({(int)response.StatusCode}).");
        }

        using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        var root = json.RootElement;
        var providerStatus = Text(root, "status") ?? "unknown";
        var status = MapStatus(providerStatus);
        int? segments = int.TryParse(Text(root, "num_segments"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
        var errorCode = root.TryGetProperty("error_code", out var e) && e.ValueKind == JsonValueKind.Number
            ? e.GetInt32().ToString(CultureInfo.InvariantCulture)
            : null;
        return new SmsStatusResult(providerMessageId, status, providerStatus, BilledSegments(status, segments), errorCode);
    }

    public bool TryParseStatusCallback(Uri url, IReadOnlyDictionary<string, string> form, string? signature, out SmsStatusResult status)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(form);
        status = null!;
        if (!settings.IsConfigured || string.IsNullOrEmpty(signature) || !IsValidSignature(settings.AuthToken!, url, form, signature))
        {
            return false;
        }

        if (!form.TryGetValue("AccountSid", out var account) || !string.Equals(account, settings.AccountSid, StringComparison.Ordinal))
        {
            return false;
        }

        var sid = form.GetValueOrDefault("MessageSid") ?? form.GetValueOrDefault("SmsSid");
        var providerStatus = form.GetValueOrDefault("MessageStatus") ?? form.GetValueOrDefault("SmsStatus");
        if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(providerStatus))
        {
            return false;
        }

        var mapped = MapStatus(providerStatus);
        // Callbacks do not reliably carry the billed segment count; the dispatcher reads it with GetStatusAsync.
        int? billed = mapped == SmsStatuses.Failed ? 0 : null;
        status = new SmsStatusResult(sid, mapped, providerStatus, billed, form.GetValueOrDefault("ErrorCode") is { Length: > 0 } code ? code : null);
        return true;
    }

    /// <summary>Twilio's message statuses mapped to Booker's (spec §27).</summary>
    public static string MapStatus(string providerStatus) => providerStatus.ToLowerInvariant() switch
    {
        "sent" => SmsStatuses.Sent,
        "delivered" or "read" => SmsStatuses.Delivered,
        "undelivered" => SmsStatuses.Undelivered,
        "failed" or "canceled" => SmsStatuses.Failed,
        _ => SmsStatuses.Submitted, // accepted, scheduled, queued, sending
    };

    /// <summary>
    /// Segments the business pays for. Twilio does not charge for a message that failed before it left (status
    /// failed); it does charge for one that went out and was not delivered (undelivered), so those keep their count.
    /// </summary>
    public static int? BilledSegments(string status, int? segments) => status == SmsStatuses.Failed ? 0 : segments;

    /// <summary>
    /// Twilio's request signature: HMAC-SHA1, keyed with the auth token, over the full callback URL followed by each
    /// POST parameter name and value, sorted by name; Base64-encoded.
    /// </summary>
    public static bool IsValidSignature(string authToken, Uri url, IReadOnlyDictionary<string, string> form, string signature)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(form);
        var expected = Sign(authToken, url, form);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature ?? string.Empty));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms", Justification = "Twilio defines its request signature as HMAC-SHA1; it is verified, not chosen.")]
    public static string Sign(string authToken, Uri url, IReadOnlyDictionary<string, string> form)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(form);
        var data = new StringBuilder(url.ToString());
        foreach (var pair in form.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            data.Append(pair.Key).Append(pair.Value);
        }

        return Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(authToken), Encoding.UTF8.GetBytes(data.ToString())));
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path)
    {
        if (!settings.IsConfigured)
        {
            throw new SmsProviderUnavailableException("Twilio is not configured.");
        }

        var uri = new Uri(settings.BaseUrl, $"2010-04-01/Accounts/{Uri.EscapeDataString(settings.AccountSid!)}/{path}");
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.AccountSid}:{settings.AuthToken}")));
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new SmsProviderUnavailableException("Twilio could not be reached.", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SmsProviderUnavailableException("Twilio did not answer in time.", exception);
        }

        // Rate limits, Twilio outages and our own credential problems are temporary: retry later rather than give up.
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            || (int)response.StatusCode >= 500)
        {
            var code = (int)response.StatusCode;
            response.Dispose();
            throw new SmsProviderUnavailableException($"Twilio is unavailable ({code}).");
        }

        return response;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        }
        catch (JsonException exception)
        {
            throw new SmsProviderUnavailableException("Twilio returned an unreadable answer.", exception);
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        } : null;
}
