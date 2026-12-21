using System.Globalization;
using System.Text.Json;
using Booker.Application.Abstractions;
using Booker.Application.Sms;
using Booker.Domain.Exceptions;
using Booker.Domain.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booker.Application.Notifications;

/// <summary>
/// Sends what is due in the notification queue (spec §27, §30, SMS.md §4.3 and §5). For each SMS: re-checks the
/// appointment, the customer's consent and the business's settings immediately before sending; writes the message
/// from the template; holds its credits; submits it; then consumes the credits if the provider accepted it, or
/// returns them if it refused or could not be reached. A message that cannot be sent for lack of credits is recorded
/// and the business told, never sent late. Emails to the business use the same queue. Delivery callbacks and status
/// checks then settle the provider's billed segments.
/// </summary>
public sealed partial class NotificationDispatcher(
    INotificationRepository repository,
    SmsWalletService wallet,
    ISmsProvider provider,
    IEmailSender email,
    TimeProvider clock,
    IOptions<NotificationOptions> options,
    ILogger<NotificationDispatcher> logger)
{
    private static readonly string[] ActiveStatuses = ["Pending", "Confirmed"];

    private NotificationOptions Settings => options.Value;

    /// <summary>Sends what is due, a batch at a time. Returns how many notifications were taken.</summary>
    public async Task<int> DispatchDueAsync(int batchSize = 20, int? onlyTenantId = null, CancellationToken cancellationToken = default)
    {
        var items = await repository.ClaimAsync(batchSize, 120, onlyTenantId, cancellationToken).ConfigureAwait(false);
        foreach (var item in items)
        {
            try
            {
                if (item.Channel == "Sms")
                {
                    await SendSmsAsync(item, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await SendEmailAsync(item, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is BookerException or InvalidOperationException or HttpRequestException)
            {
                LogFailed(logger, exception, item.Id, item.Kind);
                await repository.RetryAsync(item.TenantId, item.Id, exception.GetType().Name, Settings.MaxAttempts, CancellationToken.None).ConfigureAwait(false);
            }
        }

        return items.Count;
    }

    // ------------------------------------------------------------------ SMS

    private async Task SendSmsAsync(NotificationQueueItem item, CancellationToken cancellationToken)
    {
        var context = await repository.GetSmsContextAsync(item.TenantId, item.Id, cancellationToken).ConfigureAwait(false);
        if (context is null)
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Skipped", "NotFound", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.MessageStatus is "Submitting")
        {
            // A worker stopped between holding the credits and hearing back from the provider. Sending again could
            // send twice; the message is failed for review and the held credits returned.
            if (context.CreditReference is { } held)
            {
                await ReleaseQuietlyAsync(item.TenantId, held, "SubmitUnknown", cancellationToken).ConfigureAwait(false);
            }

            await repository.SetMessageStatusAsync(item.TenantId, context.MessageId!.Value, "Failed", null, null, "Unknown", cancellationToken).ConfigureAwait(false);
            await repository.CompleteAsync(item.TenantId, item.Id, "Failed", "SubmitUnknown", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.MessageStatus is "Submitted" or "Sent" or "Delivered" or "Undelivered")
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Sent", null, null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var number = PhoneNumbers.ToE164(context.Phone, PhoneNumbers.CountryFromCulture(context.TenantCulture));
        var skip = SkipReason(context, number, now);
        if (skip is not null)
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Skipped", skip, null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var values = SmsMessageFormatter.AppointmentValues(
            context.BusinessName, context.CurrentStartUtc!.Value, context.TimeZoneId, context.Culture, context.StaffName, context.CustomerGivenName,
            context.CustomerName);
        var body = SmsMessageFormatter.Render(context.TemplateBody!, values);
        var info = SmsSegmentCalculator.Calculate(body);
        if (info.Segments == 0)
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Skipped", "Empty", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var message = await repository.CreateMessageAsync(
            item.TenantId, item.Id, context.CustomerId, number!, body, info.Encoding, info.Segments, provider.ProviderCode, cancellationToken).ConfigureAwait(false);

        // Hold the credits first (SMS.md §4.3): without them, nothing is sent and the business is told.
        var reference = $"sms:{message.Id}:{item.Attempts}";
        try
        {
            await wallet.ReserveAsync(item.TenantId, reference, info.Credits, cancellationToken).ConfigureAwait(false);
        }
        catch (InsufficientSmsCreditException)
        {
            await repository.SetMessageStatusAsync(item.TenantId, message.Id, "Failed", null, null, "NoCredits", cancellationToken).ConfigureAwait(false);
            await repository.CompleteAsync(item.TenantId, item.Id, "FailedInsufficientCredits", "NoCredits", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        await repository.SetMessageStatusAsync(item.TenantId, message.Id, "Submitting", reference, null, null, cancellationToken).ConfigureAwait(false);
        SmsSubmitResult result;
        try
        {
            result = await provider.SubmitAsync(
                new SmsSubmitRequest(number!, body, context.SenderId, CallbackUrl(), $"kb-sms-{item.TenantId}-{message.Id}-{item.Attempts}"),
                cancellationToken).ConfigureAwait(false);
        }
        catch (SmsProviderUnavailableException exception)
        {
            await wallet.ReleaseAsync(item.TenantId, reference, "ProviderUnavailable", CancellationToken.None).ConfigureAwait(false);
            await repository.SetMessageStatusAsync(item.TenantId, message.Id, "Pending", null, null, null, CancellationToken.None).ConfigureAwait(false);
            LogUnavailable(logger, exception, item.Id);
            await repository.RetryAsync(item.TenantId, item.Id, "ProviderUnavailable", Settings.MaxAttempts, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        if (result.Accepted)
        {
            await repository.SetMessageStatusAsync(item.TenantId, message.Id, "Submitted", reference, result.ProviderMessageId, null, CancellationToken.None)
                .ConfigureAwait(false);
            await wallet.ConsumeAsync(item.TenantId, reference, CancellationToken.None).ConfigureAwait(false);
            await repository.CompleteAsync(item.TenantId, item.Id, "Sent", null, null, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        // Refused before sending (invalid number, opted out): nothing was charged, so the credits return.
        await wallet.ReleaseAsync(item.TenantId, reference, "ProviderRejected", CancellationToken.None).ConfigureAwait(false);
        await repository.SetMessageStatusAsync(item.TenantId, message.Id, "Failed", reference, null, Truncate(result.ErrorCode, 20), CancellationToken.None)
            .ConfigureAwait(false);
        if (result.RecipientOptedOut && context.CustomerId is { } customerId)
        {
            await repository.SetCustomerOptOutAsync(item.TenantId, customerId, CancellationToken.None).ConfigureAwait(false);
        }

        await repository.CompleteAsync(item.TenantId, item.Id, "Failed", result.RecipientOptedOut ? "OptedOut" : "ProviderRejected", result.ErrorCode,
            CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Why a notification must not be sent now (spec §27: validate the appointment immediately before sending).</summary>
    public static string? SkipReason(SmsNotificationContext context, string? number, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.KindEnabled)
        {
            return "Disabled";
        }

        if (!context.RuleActive)
        {
            return "RuleRemoved";
        }

        if (context.AppointmentStatus is null || context.CurrentStartUtc is null)
        {
            return "AppointmentMissing";
        }

        var cancellation = context.Kind == NotificationKinds.Cancellation;
        if (!cancellation && !ActiveStatuses.Contains(context.AppointmentStatus, StringComparer.Ordinal))
        {
            return "AppointmentNotActive";
        }

        if (!cancellation && !context.IsAttending)
        {
            return "NotAttending";
        }

        if (context.Kind is NotificationKinds.Reminder or NotificationKinds.Reschedule && context.QueuedStartUtc != context.CurrentStartUtc)
        {
            return "AppointmentMoved";
        }

        if (context.CurrentStartUtc <= nowUtc)
        {
            return "AppointmentPassed";
        }

        if (context.StaleAfterUtc is { } stale && stale <= nowUtc)
        {
            return "Stale";
        }

        if (!context.CustomerAcceptsSms || context.CustomerArchived)
        {
            return "OptedOut";
        }

        if (number is null)
        {
            return "NoValidNumber";
        }

        return context.TemplateBody is null ? "NoTemplate" : null;
    }

    // ------------------------------------------------------------------ Delivery status and billed segments

    /// <summary>
    /// Applies a provider status (callback or check). Once the status is final the provider's billed segments are
    /// settled against the message's credits (SMS.md §4.3): fewer return the difference, more take the extra as far
    /// as the balance allows. Delivery failures the provider charged for are not refunded (spec §26).
    /// </summary>
    public async Task<bool> ApplyStatusAsync(SmsStatusResult status, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(status);
        var applied = await repository.ApplyProviderStatusAsync(
            provider.ProviderCode, status.ProviderMessageId, status.Status, status.ProviderStatus, Truncate(status.ErrorCode, 20), cancellationToken).ConfigureAwait(false);
        if (applied is null)
        {
            return false;
        }

        if (!SmsStatuses.IsFinal(status.Status) || applied.CreditsSettled || applied.CreditReference is not { } reference)
        {
            return true;
        }

        var billed = status.SegmentsBilled;
        if (billed is null)
        {
            try
            {
                billed = (await provider.GetStatusAsync(status.ProviderMessageId, cancellationToken).ConfigureAwait(false)).SegmentsBilled;
            }
            catch (SmsProviderUnavailableException)
            {
                return true; // the periodic status check settles it later
            }
        }

        if (billed is { } segments)
        {
            await wallet.SettleUsageAsync(applied.TenantId, reference, segments, cancellationToken).ConfigureAwait(false);
            await repository.MarkSettledAsync(applied.TenantId, applied.MessageId, segments, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Asks the provider about messages with no final status yet, so every message is eventually settled.</summary>
    public async Task<int> CheckUnsettledAsync(int batchSize = 50, int? onlyTenantId = null, int olderThanMinutes = 10, CancellationToken cancellationToken = default)
    {
        var messages = await repository.ListUnsettledAsync(olderThanMinutes, batchSize, onlyTenantId, cancellationToken).ConfigureAwait(false);
        var settled = 0;
        foreach (var message in messages.Where(m => m.ProviderCode == provider.ProviderCode))
        {
            try
            {
                var status = await provider.GetStatusAsync(message.ProviderMessageId, cancellationToken).ConfigureAwait(false);
                await ApplyStatusAsync(status, cancellationToken).ConfigureAwait(false);
                settled++;
            }
            catch (Exception exception) when (exception is SmsProviderUnavailableException or BookerException)
            {
                LogStatusFailed(logger, exception, message.MessageId);
            }
        }

        return settled;
    }

    // ------------------------------------------------------------------ Email to the business

    private async Task SendEmailAsync(NotificationQueueItem item, CancellationToken cancellationToken)
    {
        var context = await repository.GetEmailContextAsync(item.TenantId, item.Id, cancellationToken).ConfigureAwait(false);
        if (context is null)
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Skipped", "NotFound", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Recipients.Count == 0)
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Skipped", "NoRecipient", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Subject is null || context.Body is null)
        {
            await repository.CompleteAsync(item.TenantId, item.Id, "Failed", "NoTemplate", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var values = EmailValues(context, Settings.PublicBaseUrl);
        var subject = SmsMessageFormatter.Render(context.Subject, values);
        var text = SmsMessageFormatter.Render(context.Body, values);
        var html = "<p>" + System.Net.WebUtility.HtmlEncode(text).Replace("\n\n", "</p><p>", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal) + "</p>";
        foreach (var recipient in context.Recipients)
        {
            await email.SendAsync(new EmailMessage(recipient, subject, html, text, "Sms." + context.Kind), cancellationToken).ConfigureAwait(false);
        }

        await repository.CompleteAsync(item.TenantId, item.Id, "Sent", null, null, cancellationToken).ConfigureAwait(false);
    }

    public static Dictionary<string, string?> EmailValues(EmailNotificationContext context, string publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(context);
        var culture = CultureInfo.GetCultureInfo(context.Culture);
        var credits = context.AvailableCredits;
        decimal? amount = null;
        var currency = context.CurrencyCode;
        if (context.DataJson is { } json)
        {
            using var data = JsonDocument.Parse(json);
            if (data.RootElement.TryGetProperty("credits", out var c) && c.TryGetInt32(out var n))
            {
                credits = n;
            }

            if (data.RootElement.TryGetProperty("amount", out var a) && a.TryGetDecimal(out var m))
            {
                amount = m;
            }

            if (data.RootElement.TryGetProperty("currency", out var cur) && cur.GetString() is { } code)
            {
                currency = code;
            }
        }

        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["{BusinessName}"] = context.BusinessName,
            ["{Credits}"] = credits.ToString("N0", culture),
            ["{Amount}"] = amount is { } value ? FormatMoney(value, currency, culture) : string.Empty,
            ["{Link}"] = publicBaseUrl.TrimEnd('/') + "/app/sms",
        };
    }

    private static string FormatMoney(decimal amount, string currency, CultureInfo culture)
    {
        var format = (NumberFormatInfo)culture.NumberFormat.Clone();
        format.CurrencySymbol = currency switch { "GBP" => "£", "EUR" => "€", _ => currency + " " };
        return amount.ToString("C", format);
    }

    private Uri? CallbackUrl() =>
        Uri.TryCreate(Settings.PublicBaseUrl.TrimEnd('/') + "/webhooks/sms/" + provider.ProviderCode.ToLowerInvariant(), UriKind.Absolute, out var url) ? url : null;

    private async Task ReleaseQuietlyAsync(int tenantId, string reference, string note, CancellationToken cancellationToken)
    {
        try
        {
            await wallet.ReleaseAsync(tenantId, reference, note, cancellationToken).ConfigureAwait(false);
        }
        catch (BookerException)
        {
            // Already consumed or released: nothing to return.
        }
    }

    private static string? Truncate(string? value, int length) => value is null || value.Length <= length ? value : value[..length];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification {NotificationId} ({Kind}) failed; it will be retried.")]
    private static partial void LogFailed(ILogger logger, Exception exception, long notificationId, string kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The SMS provider could not be reached for notification {NotificationId}; it will be retried.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception, long notificationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The status of SMS message {MessageId} could not be checked.")]
    private static partial void LogStatusFailed(ILogger logger, Exception exception, long messageId);
}
