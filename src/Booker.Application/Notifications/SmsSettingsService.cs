using Booker.Application.Payments;
using Booker.Domain.Exceptions;
using Booker.Domain.Messaging;

namespace Booker.Application.Notifications;

/// <summary>
/// What a business configures for SMS (spec §27–§29): which messages go out, reminder lead times, the wording in
/// English and French with a live preview of characters, encoding, segments and credits, the sender id, low-balance
/// thresholds and automatic top-up. Messages stay transactional only (no marketing).
/// </summary>
public sealed class SmsSettingsService(INotificationRepository repository, BillingService billing, ICreditPurchaseGateway stripe)
{
    /// <summary>The wording the owner agrees to when switching automatic top-up on; recorded with the consent.</summary>
    public const string AutoTopUpConsentVersion = "2026-12-v1";

    public static readonly IReadOnlyList<string> Cultures = ["en-GB", "fr-FR"];

    public async Task<SmsSettings> GetAsync(int tenantId, CancellationToken cancellationToken = default) =>
        await repository.GetSettingsAsync(tenantId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();

    public Task<IReadOnlyList<SmsTemplate>> ListTemplatesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.ListTemplatesAsync(tenantId, cancellationToken);

    public Task<IReadOnlyList<SmsHistoryEntry>> ListHistoryAsync(int tenantId, CancellationToken cancellationToken = default) =>
        repository.ListHistoryAsync(tenantId, 50, cancellationToken);

    public Task SaveAsync(int tenantId, SmsSettingsUpdate update, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        var senderId = string.IsNullOrWhiteSpace(update.SenderId) ? null : update.SenderId.Trim();
        if (senderId is not null && !IsValidSenderId(senderId))
        {
            throw new DomainValidationException("Sms.SenderIdInvalid");
        }

        return repository.SaveSettingsAsync(tenantId, update with { SenderId = senderId }, actorUserId, cancellationToken);
    }

    /// <summary>
    /// An alphanumeric sender id: 3 to 11 characters, letters, digits and spaces, with at least one letter
    /// (carrier rule: an all-digit id would look like a phone number).
    /// </summary>
    public static bool IsValidSenderId(string value) =>
        value.Length is >= 3 and <= 11
        && value.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or ' ')
        && value.Any(char.IsAsciiLetter);

    /// <summary>Adds a reminder <paramref name="hours"/> before the appointment (half an hour to seven days).</summary>
    public Task<int> AddReminderAsync(int tenantId, decimal hours, long actorUserId, CancellationToken cancellationToken = default)
    {
        if (hours is < 0.5m or > 168m)
        {
            throw new DomainValidationException("Sms.LeadInvalid");
        }

        return repository.AddReminderRuleAsync(tenantId, (int)Math.Round(hours * 60m, MidpointRounding.AwayFromZero), actorUserId, cancellationToken);
    }

    public Task RemoveReminderAsync(int tenantId, int ruleId, long actorUserId, CancellationToken cancellationToken = default) =>
        repository.RemoveReminderRuleAsync(tenantId, ruleId, actorUserId, cancellationToken);

    public Task SetThresholdsAsync(int tenantId, string? thresholds, long actorUserId, CancellationToken cancellationToken = default) =>
        repository.SetThresholdsAsync(tenantId, (thresholds ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal), actorUserId, cancellationToken);

    public Task SaveTemplateAsync(int tenantId, string kind, string culture, string? body, long actorUserId, CancellationToken cancellationToken = default)
    {
        if (!NotificationKinds.Sms.Contains(kind, StringComparer.Ordinal) || !Cultures.Contains(culture, StringComparer.Ordinal) || body?.Length > 1000)
        {
            throw new DomainValidationException("Sms.TemplateInvalid");
        }

        return repository.SaveTemplateAsync(tenantId, kind, culture, body, actorUserId, cancellationToken);
    }

    /// <summary>
    /// The message as a customer would get it, with sample values (next Tuesday at 14:30, the business's name),
    /// and its character count, encoding, segments and credits (spec §26).
    /// </summary>
    public static SmsPreview Preview(string? template, string culture, string businessName, DateTime sampleStartUtc, string? timeZoneId)
    {
        var values = SmsMessageFormatter.AppointmentValues(
            businessName, sampleStartUtc, timeZoneId, Cultures.Contains(culture, StringComparer.Ordinal) ? culture : "en-GB", "Sam", "Alex", null);
        var text = SmsMessageFormatter.Render(template ?? string.Empty, values);
        return new SmsPreview(text, SmsSegmentCalculator.Calculate(text));
    }

    /// <summary>
    /// The dashboard's low-balance warning (spec §28): shown while the balance is at or below one of the business's
    /// thresholds, once it uses SMS at all, with how many messages could not be sent for lack of credits this week.
    /// </summary>
    public static SmsLowBalanceWarning? Warning(SmsSettings settings, int availableCredits, IReadOnlyList<SmsHistoryEntry> history, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(history);
        var usesSms = settings.RemindersEnabled || settings.ConfirmationsEnabled || settings.CancellationsEnabled || settings.ReschedulesEnabled;
        var notSent = history.Count(h => h.Status == "FailedInsufficientCredits" && (h.CompletedUtc ?? h.ScheduledForUtc) >= nowUtc.AddDays(-7));
        var crossed = settings.Thresholds.Where(t => availableCredits <= t.Threshold).Select(t => t.Threshold).ToList();
        if (!usesSms || (crossed.Count == 0 && notSent == 0))
        {
            return null;
        }

        return new SmsLowBalanceWarning(
            availableCredits, crossed.Count == 0 ? null : crossed.Min(), notSent, settings.AutoTopUpEnabled && settings.AutoTopUpPausedReason is null);
    }

    // ------------------------------------------------------------------ Automatic top-up (spec §29)

    public Task ConfigureAutoTopUpAsync(int tenantId, AutoTopUpUpdate update, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return repository.ConfigureAutoTopUpAsync(tenantId, update, AutoTopUpConsentVersion, actorUserId, cancellationToken);
    }

    /// <summary>Stripe Checkout in setup mode, to save a card for automatic top-ups. The card is stored by webhook.</summary>
    public async Task<Uri> StartCardSetupAsync(
        int tenantId, string businessName, string? email, string currencyCode, Uri successUrl, Uri cancelUrl, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (!billing.Enabled)
        {
            throw new DomainValidationException("Billing.Unavailable");
        }

        var customer = await billing.EnsureCustomerAsync(tenantId, businessName, email, cancellationToken).ConfigureAwait(false);
        var session = await stripe.CreateSetupCheckoutAsync(
            tenantId, customer, currencyCode, successUrl, cancelUrl, $"kb-sms-setup-{tenantId}-{nowUtc:yyyyMMddHHmm}", cancellationToken).ConfigureAwait(false);
        return session.Url;
    }
}
