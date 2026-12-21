using Booker.Domain.Messaging;

namespace Booker.Application.Notifications;

/// <summary>Notification settings (SMS.md §5–§8).</summary>
public sealed class NotificationOptions
{
    public const string Section = "Notifications";

    /// <summary>Where links in emails and provider callbacks point (production: https://www.keybooker.com).</summary>
    public string PublicBaseUrl { get; set; } = "https://www.keybooker.com";

    /// <summary>How far ahead reminders are planned into the queue.</summary>
    public int ReminderHorizonMinutes { get; set; } = 2880;

    /// <summary>Attempts before a notification that keeps failing for a temporary reason is given up.</summary>
    public int MaxAttempts { get; set; } = 5;
}

// ------------------------------------------------------------------ The SMS provider port (SMS.md §8)

/// <summary>A message to send. <c>From</c> is the business's alphanumeric sender id, or null for the default number.</summary>
public sealed record SmsSubmitRequest(string To, string Body, string? From, Uri? StatusCallback, string IdempotencyKey);

/// <summary>
/// The provider's answer: accepted with its id, or refused for good (invalid number, opted out) with its error code.
/// A temporary failure (network, provider down, rate limit) is thrown as <see cref="SmsProviderUnavailableException"/>.
/// </summary>
public sealed record SmsSubmitResult(bool Accepted, string? ProviderMessageId, string? ErrorCode, bool RecipientOptedOut = false);

/// <summary>A message's status at the provider, mapped to Booker's, with the segments billed once known.</summary>
public sealed record SmsStatusResult(string ProviderMessageId, string Status, string ProviderStatus, int? SegmentsBilled, string? ErrorCode);

public sealed class SmsProviderUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Sends SMS. Twilio first (Infrastructure); replaceable (spec §27).</summary>
public interface ISmsProvider
{
    string ProviderCode { get; }

    Task<SmsSubmitResult> SubmitAsync(SmsSubmitRequest request, CancellationToken cancellationToken = default);

    Task<SmsStatusResult> GetStatusAsync(string providerMessageId, CancellationToken cancellationToken = default);

    /// <summary>Checks a status callback's signature and reads it. False when it is not a genuine callback.</summary>
    bool TryParseStatusCallback(Uri url, IReadOnlyDictionary<string, string> form, string? signature, out SmsStatusResult status);
}

/// <summary>Booker's SMS statuses (spec §27).</summary>
public static class SmsStatuses
{
    public const string Submitted = "Submitted";
    public const string Sent = "Sent";
    public const string Delivered = "Delivered";
    public const string Failed = "Failed";
    public const string Undelivered = "Undelivered";

    public static bool IsFinal(string status) => status is Delivered or Failed or Undelivered;
}

// ------------------------------------------------------------------ Queue and context

public static class NotificationKinds
{
    public const string Confirmation = "Confirmation";
    public const string Reminder = "Reminder";
    public const string Cancellation = "Cancellation";
    public const string Reschedule = "Reschedule";
    public const string LowBalance = "LowBalance";
    public const string SmsNotSent = "SmsNotSent";
    public const string AutoTopUpSucceeded = "AutoTopUpSucceeded";
    public const string AutoTopUpFailed = "AutoTopUpFailed";

    /// <summary>The SMS kinds a business sends to its customers, in display order.</summary>
    public static readonly IReadOnlyList<string> Sms = [Confirmation, Reminder, Reschedule, Cancellation];
}

public sealed record NotificationQueueItem(long Id, int TenantId, string Kind, string Channel, int Attempts);

/// <summary>An SMS notification as it stands immediately before sending.</summary>
public sealed record SmsNotificationContext(
    long Id, string Kind, long? AppointmentId, long? CustomerId, int? ReminderRuleId, DateTime? QueuedStartUtc, DateTime? StaleAfterUtc, int Attempts,
    string BusinessName, string TenantCulture, DateTime? CurrentStartUtc, string? TimeZoneId, string? AppointmentStatus, string? CustomerGivenName,
    string? CustomerName, string? Phone, bool CustomerAcceptsSms, bool CustomerArchived, bool IsAttending, string? StaffName, string? SenderId, bool KindEnabled,
    bool RuleActive, string Culture, string? TemplateBody, long? MessageId, string? MessageStatus, string? CreditReference);

public sealed record EmailNotificationContext(
    string Kind, string? DataJson, string BusinessName, string Culture, int AvailableCredits, string CurrencyCode, string? Subject, string? Body,
    IReadOnlyList<string> Recipients);

public sealed record SmsMessageRecord(long Id, string Status, string? CreditReference, bool IsNew);

public sealed record SmsProviderStatusApplied(int TenantId, long MessageId, long? CustomerId, string? CreditReference, string Status, bool CreditsSettled);

public sealed record UnsettledSmsMessage(int TenantId, long MessageId, string ProviderCode, string ProviderMessageId);

/// <summary>One line of the business's SMS history.</summary>
public sealed record SmsHistoryEntry(
    long Id, string Kind, string Status, string? Reason, DateTime ScheduledForUtc, DateTime? CompletedUtc, DateTime? AppointmentStartUtc, string? CustomerName,
    string? MessageStatus, int? SegmentsEstimated, int? SegmentsBilled, string? ErrorCode);

// ------------------------------------------------------------------ Settings

public sealed record SmsReminderRule(int Id, int LeadMinutes);

public sealed record SmsThreshold(int Threshold, bool IsArmed);

public sealed record SmsSettings(
    bool RemindersEnabled, bool ConfirmationsEnabled, bool CancellationsEnabled, bool ReschedulesEnabled, string? SenderId, bool AutoTopUpEnabled,
    int? AutoTopUpThreshold, string? AutoTopUpPackageCode, decimal? AutoTopUpMonthlyLimit, int? AutoTopUpMaxPerMonth, bool AutoTopUpNotify,
    bool HasPaymentMethod, DateTime? AutoTopUpConsentUtc, string? AutoTopUpPausedReason, IReadOnlyList<SmsReminderRule> Rules,
    IReadOnlyList<SmsThreshold> Thresholds);

public sealed record SmsTemplate(string Kind, string Culture, string Body, string DefaultBody, bool IsCustom);

public sealed record SmsSettingsUpdate(bool RemindersEnabled, bool ConfirmationsEnabled, bool CancellationsEnabled, bool ReschedulesEnabled, string? SenderId);

public sealed record AutoTopUpUpdate(bool Enabled, int? Threshold, string? PackageCode, decimal? MonthlyLimit, int? MaxPerMonth, bool Notify);

/// <summary>The low-balance warning: the balance, the lowest threshold it is at or below, and messages not sent this week.</summary>
public sealed record SmsLowBalanceWarning(int AvailableCredits, int? Threshold, int NotSentThisWeek, bool AutoTopUpOn);

/// <summary>A preview of a message as the customer would get it (spec §26).</summary>
public sealed record SmsPreview(string Text, SmsSegmentInfo Info);

/// <summary>An automatic top-up started by the database, to be charged off-session.</summary>
public sealed record AutoTopUpStart(
    int TenantId, long PurchaseId, int Credits, decimal Amount, string CurrencyCode, string StripeCustomerId, string StripePaymentMethodId);

/// <summary>Notifications, SMS messages and SMS settings, through stored procedures only.</summary>
public interface INotificationRepository
{
    Task<int> ScheduleFromOutboxAsync(int batchSize, int? onlyTenantId = null, CancellationToken cancellationToken = default);

    Task<int> PlanRemindersAsync(int horizonMinutes, int? onlyTenantId = null, CancellationToken cancellationToken = default);

    Task<int> EvaluateLowBalanceAsync(int? onlyTenantId = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationQueueItem>> ClaimAsync(int batchSize, int leaseSeconds, int? onlyTenantId = null, CancellationToken cancellationToken = default);

    Task<SmsNotificationContext?> GetSmsContextAsync(int tenantId, long id, CancellationToken cancellationToken = default);

    Task<EmailNotificationContext?> GetEmailContextAsync(int tenantId, long id, CancellationToken cancellationToken = default);

    Task CompleteAsync(int tenantId, long id, string status, string? reason, string? lastError, CancellationToken cancellationToken = default);

    Task<string?> RetryAsync(int tenantId, long id, string lastError, int maxAttempts, CancellationToken cancellationToken = default);

    Task<SmsMessageRecord> CreateMessageAsync(
        int tenantId, long queueId, long? customerId, string toNumber, string body, SmsEncoding encoding, int segments, string providerCode,
        CancellationToken cancellationToken = default);

    Task SetMessageStatusAsync(
        int tenantId, long messageId, string status, string? creditReference, string? providerMessageId, string? errorCode, CancellationToken cancellationToken = default);

    Task<SmsProviderStatusApplied?> ApplyProviderStatusAsync(
        string providerCode, string providerMessageId, string status, string providerStatus, string? errorCode, CancellationToken cancellationToken = default);

    Task MarkSettledAsync(int tenantId, long messageId, int segmentsBilled, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UnsettledSmsMessage>> ListUnsettledAsync(int olderThanMinutes, int batchSize, int? onlyTenantId = null, CancellationToken cancellationToken = default);

    Task SetCustomerOptOutAsync(int tenantId, long customerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsHistoryEntry>> ListHistoryAsync(int tenantId, int top, CancellationToken cancellationToken = default);

    Task<SmsSettings?> GetSettingsAsync(int tenantId, CancellationToken cancellationToken = default);

    Task SaveSettingsAsync(int tenantId, SmsSettingsUpdate update, long actorUserId, CancellationToken cancellationToken = default);

    Task<int> AddReminderRuleAsync(int tenantId, int leadMinutes, long actorUserId, CancellationToken cancellationToken = default);

    Task RemoveReminderRuleAsync(int tenantId, int ruleId, long actorUserId, CancellationToken cancellationToken = default);

    Task SetThresholdsAsync(int tenantId, string thresholds, long actorUserId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsTemplate>> ListTemplatesAsync(int tenantId, CancellationToken cancellationToken = default);

    Task SaveTemplateAsync(int tenantId, string kind, string culture, string? body, long actorUserId, CancellationToken cancellationToken = default);

    Task ConfigureAutoTopUpAsync(int tenantId, AutoTopUpUpdate update, string consentVersion, long actorUserId, CancellationToken cancellationToken = default);

    Task<int?> SetAutoTopUpPaymentMethodAsync(string stripeCustomerId, string paymentMethodId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AutoTopUpStart>> BeginAutoTopUpsAsync(int batchSize, int? onlyTenantId = null, CancellationToken cancellationToken = default);

    Task AbandonPurchaseAsync(int tenantId, long purchaseId, CancellationToken cancellationToken = default);

    Task SetPurchasePaymentIntentAsync(int tenantId, long purchaseId, string paymentIntentId, CancellationToken cancellationToken = default);

    /// <returns>Null when the payment intent is not an SMS top-up.</returns>
    Task<Sms.SmsCreditCompletion?> CompletePaymentIntentAsync(string paymentIntentId, decimal amount, string currencyCode, CancellationToken cancellationToken = default);

    /// <returns>Null when the payment intent is not an SMS top-up; otherwise whether it changed anything.</returns>
    Task<bool?> FailPaymentIntentAsync(string paymentIntentId, string reason, CancellationToken cancellationToken = default);
}
