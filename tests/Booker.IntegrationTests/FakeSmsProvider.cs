using System.Collections.Concurrent;
using System.Globalization;
using Booker.Application.Notifications;
using Booker.Domain.Messaging;
using Booker.Infrastructure.Sms;

namespace Booker.IntegrationTests;

/// <summary>What the fake provider does with the next message to a number.</summary>
internal enum FakeSmsOutcome
{
    Accept,
    Unavailable,
    RejectInvalidNumber,
    RejectOptedOut,
}

internal sealed record FakeSms(string Id, string To, string? From, string Body, Uri? StatusCallback);

/// <summary>
/// The SMS provider for tests. Tests run side by side against one web host, so every behaviour is scripted per
/// destination number (each test uses its own). Status callbacks are signed and checked the way Twilio does it.
/// </summary>
internal sealed class FakeSmsProvider : ISmsProvider
{
    public const string AuthToken = "fake_twilio_auth_token_for_tests";
    public const string AccountSid = "ACfake0000000000000000000000000000";

    private long sequence;

    public string ProviderCode => "Fake";

    public ConcurrentQueue<FakeSms> Sent { get; } = new();

    public ConcurrentDictionary<string, ConcurrentQueue<FakeSmsOutcome>> Script { get; } = new(StringComparer.Ordinal);

    /// <summary>Status reported when asked about a message: (status, provider status, billed segments).</summary>
    public ConcurrentDictionary<string, SmsStatusResult> Statuses { get; } = new(StringComparer.Ordinal);

    public IReadOnlyList<FakeSms> SentTo(string e164) => [.. Sent.Where(m => m.To == e164)];

    public void Next(string e164, params FakeSmsOutcome[] outcomes)
    {
        var queue = Script.GetOrAdd(e164, _ => new ConcurrentQueue<FakeSmsOutcome>());
        foreach (var outcome in outcomes)
        {
            queue.Enqueue(outcome);
        }
    }

    public Task<SmsSubmitResult> SubmitAsync(SmsSubmitRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var outcome = Script.TryGetValue(request.To, out var queue) && queue.TryDequeue(out var scripted) ? scripted : FakeSmsOutcome.Accept;
        switch (outcome)
        {
            case FakeSmsOutcome.Unavailable:
                throw new SmsProviderUnavailableException("Fake provider unavailable.");
            case FakeSmsOutcome.RejectInvalidNumber:
                return Task.FromResult(new SmsSubmitResult(false, null, "21211"));
            case FakeSmsOutcome.RejectOptedOut:
                return Task.FromResult(new SmsSubmitResult(false, null, TwilioSmsProvider.OptedOutError, RecipientOptedOut: true));
        }

        var id = "SMfake" + Interlocked.Increment(ref sequence).ToString("D10", CultureInfo.InvariantCulture);
        Sent.Enqueue(new FakeSms(id, request.To, request.From, request.Body, request.StatusCallback));
        Statuses[id] = new SmsStatusResult(id, SmsStatuses.Sent, "sent", null, null);
        return Task.FromResult(new SmsSubmitResult(true, id, null));
    }

    public Task<SmsStatusResult> GetStatusAsync(string providerMessageId, CancellationToken cancellationToken = default) =>
        Statuses.TryGetValue(providerMessageId, out var status)
            ? Task.FromResult(status)
            : throw new SmsProviderUnavailableException("Unknown message.");

    /// <summary>The provider reaches a final status and bills its segments (a status check would now say so).</summary>
    public void Finish(string providerMessageId, string providerStatus, int? billedSegments = null)
    {
        var body = Sent.Single(m => m.Id == providerMessageId).Body;
        var status = TwilioSmsProvider.MapStatus(providerStatus);
        Statuses[providerMessageId] = new SmsStatusResult(
            providerMessageId, status, providerStatus,
            TwilioSmsProvider.BilledSegments(status, billedSegments ?? SmsSegmentCalculator.Calculate(body).Segments), null);
    }

    public bool TryParseStatusCallback(Uri url, IReadOnlyDictionary<string, string> form, string? signature, out SmsStatusResult status)
    {
        status = null!;
        if (signature is null || !TwilioSmsProvider.IsValidSignature(AuthToken, url, form, signature)
            || form.GetValueOrDefault("AccountSid") != AccountSid
            || form.GetValueOrDefault("MessageSid") is not { } sid || form.GetValueOrDefault("MessageStatus") is not { } providerStatus)
        {
            return false;
        }

        var mapped = TwilioSmsProvider.MapStatus(providerStatus);
        status = new SmsStatusResult(sid, mapped, providerStatus, mapped == SmsStatuses.Failed ? 0 : null, form.GetValueOrDefault("ErrorCode"));
        return true;
    }
}
