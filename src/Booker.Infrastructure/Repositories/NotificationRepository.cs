using Booker.Application.Notifications;
using Booker.Application.Sms;
using Booker.Domain.Messaging;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

/// <summary>The notification queue, SMS messages and SMS settings (SMS.md §5–§8), through stored procedures only.</summary>
public sealed class NotificationRepository(IDatabaseExecutor db) : INotificationRepository
{
    public async Task<int> ScheduleFromOutboxAsync(int batchSize, int? onlyTenantId = null, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.Notification.ScheduleFromOutbox, r => r.GetInt32("Processed"),
            new ParameterBuilder().Int("@BatchSize", batchSize).Int("@OnlyTenantId", onlyTenantId), cancellationToken).ConfigureAwait(false);

    public async Task<int> PlanRemindersAsync(int horizonMinutes, int? onlyTenantId = null, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.Notification.PlanReminders, r => r.GetInt32("Planned"),
            new ParameterBuilder().Int("@HorizonMinutes", horizonMinutes).Int("@OnlyTenantId", onlyTenantId), cancellationToken).ConfigureAwait(false);

    public async Task<int> EvaluateLowBalanceAsync(int? onlyTenantId = null, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.SmsBalanceNotification.EvaluateAll, r => r.GetInt32("Queued"), new ParameterBuilder().Int("@OnlyTenantId", onlyTenantId), cancellationToken).ConfigureAwait(false);

    public Task<IReadOnlyList<NotificationQueueItem>> ClaimAsync(int batchSize, int leaseSeconds, int? onlyTenantId = null, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.NotificationQueue.Claim, r => new NotificationQueueItem(
            r.GetInt64("NotificationQueueId"), r.GetInt32("TenantId"), r.GetString("Kind"), r.GetString("Channel"), r.GetInt16("Attempts")),
            new ParameterBuilder().Int("@BatchSize", batchSize).Int("@LeaseSeconds", leaseSeconds).Int("@OnlyTenantId", onlyTenantId), cancellationToken);

    public Task<SmsNotificationContext?> GetSmsContextAsync(int tenantId, long id, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.NotificationQueue.GetSmsContext, r => new SmsNotificationContext(
            r.GetInt64("NotificationQueueId"), r.GetString("Kind"), r.GetNullableInt64("AppointmentId"), r.GetNullableInt64("CustomerId"),
            r.GetNullableInt32("SmsReminderRuleId"), r.GetNullableUtcDateTime("AppointmentStartUtc"), r.GetNullableUtcDateTime("StaleAfterUtc"), r.GetInt16("Attempts"),
            r.GetString("BusinessName"), r.GetString("TenantCulture"), r.GetNullableUtcDateTime("CurrentStartUtc"), r.GetNullableString("TimeZoneId"),
            r.GetNullableString("AppointmentStatus"), r.GetNullableString("GivenName"), r.GetNullableString("CustomerName"), r.GetNullableString("Phone"),
            r.GetNullableBoolean("SmsReminders") ?? false, r.GetNullableBoolean("IsArchived") ?? false, r.GetBoolean("IsAttending"), r.GetNullableString("StaffName"),
            r.GetNullableString("SenderId"), r.GetBoolean("KindEnabled"), r.GetBoolean("RuleActive"), r.GetString("Culture"), r.GetNullableString("TemplateBody"),
            r.GetNullableInt64("SmsMessageId"), r.GetNullableString("MessageStatus"), r.GetNullableString("CreditReference")),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@NotificationQueueId", id), cancellationToken);

    public Task<EmailNotificationContext?> GetEmailContextAsync(int tenantId, long id, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.NotificationQueue.GetEmailContext, async (reader, ct) =>
        {
            var head = await reader.ReadSingleOrDefaultAsync(r => (
                Kind: r.GetString("Kind"), Data: r.GetNullableString("DataJson"), Business: r.GetString("BusinessName"), Culture: r.GetString("Culture"),
                Credits: r.GetInt32("AvailableCredits"), Currency: r.GetString("CurrencyCode"), Subject: r.GetNullableString("Subject"), Body: r.GetNullableString("Body")),
                ct).ConfigureAwait(false);
            var emails = await reader.ReadAsync(r => r.GetString("Email"), ct).ConfigureAwait(false);
            return head.Kind is null
                ? null
                : new EmailNotificationContext(head.Kind, head.Data, head.Business, head.Culture, head.Credits, head.Currency, head.Subject, head.Body, emails);
        }, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@NotificationQueueId", id), cancellationToken);

    public Task CompleteAsync(int tenantId, long id, string status, string? reason, string? lastError, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.NotificationQueue.Complete, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@NotificationQueueId", id).VarChar("@StatusCode", status, 30).VarChar("@Reason", reason, 50)
            .NVarChar("@Error", lastError is { Length: > 400 } ? lastError[..400] : lastError, 400), cancellationToken);

    public Task<string?> RetryAsync(int tenantId, long id, string lastError, int maxAttempts, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.NotificationQueue.Retry, r => r.GetString("StatusCode"), new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@NotificationQueueId", id).NVarChar("@Error", lastError.Length > 400 ? lastError[..400] : lastError, 400)
            .Int("@MaxAttempts", maxAttempts), cancellationToken);

    public async Task<SmsMessageRecord> CreateMessageAsync(
        int tenantId, long queueId, long? customerId, string toNumber, string body, SmsEncoding encoding, int segments, string providerCode,
        CancellationToken cancellationToken = default) =>
        (await db.QuerySingleAsync(KbProcedures.SmsMessage.Create, r => new SmsMessageRecord(
            r.GetInt64("SmsMessageId"), r.GetString("StatusCode"), r.GetNullableString("CreditReference"), r.GetBoolean("IsNew")), new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@NotificationQueueId", queueId).BigInt("@CustomerId", customerId).VarChar("@ToNumber", toNumber, 20)
            .NVarChar("@Body", body, 1000).VarChar("@Encoding", encoding.ToString(), 5).Int("@Segments", segments).VarChar("@ProviderCode", providerCode, 20),
            cancellationToken).ConfigureAwait(false))!;

    public Task SetMessageStatusAsync(
        int tenantId, long messageId, string status, string? creditReference, string? providerMessageId, string? errorCode, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsMessage.SetStatus, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@SmsMessageId", messageId).VarChar("@StatusCode", status, 20).VarChar("@CreditReference", creditReference, 100)
            .VarChar("@ProviderMessageId", providerMessageId, 64).VarChar("@ErrorCode", errorCode, 20), cancellationToken);

    public Task<SmsProviderStatusApplied?> ApplyProviderStatusAsync(
        string providerCode, string providerMessageId, string status, string providerStatus, string? errorCode, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.SmsMessage.ApplyProviderStatus, r => new SmsProviderStatusApplied(
            r.GetInt32("TenantId"), r.GetInt64("SmsMessageId"), r.GetNullableInt64("CustomerId"), r.GetNullableString("CreditReference"), r.GetString("StatusCode"),
            r.GetBoolean("CreditsSettled")), new ParameterBuilder()
            .VarChar("@ProviderCode", providerCode, 20).VarChar("@ProviderMessageId", providerMessageId, 64).VarChar("@StatusCode", status, 20)
            .VarChar("@ProviderStatus", providerStatus.Length > 20 ? providerStatus[..20] : providerStatus, 20).VarChar("@ErrorCode", errorCode, 20), cancellationToken);

    public Task MarkSettledAsync(int tenantId, long messageId, int segmentsBilled, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsMessage.MarkSettled, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@SmsMessageId", messageId).Int("@SegmentsBilled", segmentsBilled), cancellationToken);

    public Task<IReadOnlyList<UnsettledSmsMessage>> ListUnsettledAsync(int olderThanMinutes, int batchSize, int? onlyTenantId = null, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsMessage.ListUnsettled, r => new UnsettledSmsMessage(
            r.GetInt32("TenantId"), r.GetInt64("SmsMessageId"), r.GetString("ProviderCode"), r.GetString("ProviderMessageId")),
            new ParameterBuilder().Int("@OlderThanMinutes", olderThanMinutes).Int("@BatchSize", batchSize).Int("@OnlyTenantId", onlyTenantId), cancellationToken);

    public Task SetCustomerOptOutAsync(int tenantId, long customerId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.Customer.SetSmsOptOut, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@CustomerId", customerId), cancellationToken);

    public Task<IReadOnlyList<SmsHistoryEntry>> ListHistoryAsync(int tenantId, int top, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.NotificationQueue.ListForTenant, r => new SmsHistoryEntry(
            r.GetInt64("NotificationQueueId"), r.GetString("Kind"), r.GetString("StatusCode"), r.GetNullableString("Reason"), r.GetUtcDateTime("ScheduledForUtc"),
            r.GetNullableUtcDateTime("CompletedUtc"), r.GetNullableUtcDateTime("AppointmentStartUtc"), r.GetNullableString("CustomerName"),
            r.GetNullableString("MessageStatus"), r.GetNullableInt32("SegmentsEstimated"), r.GetNullableInt32("SegmentsBilled"), r.GetNullableString("ErrorCode")),
            new ParameterBuilder().Int("@TenantId", tenantId).Int("@Top", top), cancellationToken);

    public Task<SmsSettings?> GetSettingsAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.SmsSettings.Get, async (reader, ct) =>
        {
            var head = await reader.ReadAsync(r => new SmsSettings(
                r.GetBoolean("RemindersEnabled"), r.GetBoolean("ConfirmationsEnabled"), r.GetBoolean("CancellationsEnabled"), r.GetBoolean("ReschedulesEnabled"),
                r.GetNullableString("SenderId"), r.GetBoolean("AutoTopUpEnabled"), r.GetNullableInt32("AutoTopUpThreshold"), r.GetNullableString("AutoTopUpPackageCode"),
                r.GetNullableDecimal("AutoTopUpMonthlyLimit"), ReadByte(r, "AutoTopUpMaxPerMonth"),
                r.GetBoolean("AutoTopUpNotify"), r.GetBoolean("HasPaymentMethod"), r.GetNullableUtcDateTime("AutoTopUpConsentUtc"),
                r.GetNullableString("AutoTopUpPausedReason"), [], []), ct).ConfigureAwait(false);
            var rules = await reader.ReadAsync(r => new SmsReminderRule(r.GetInt32("SmsReminderRuleId"), r.GetInt32("LeadMinutes")), ct).ConfigureAwait(false);
            var thresholds = await reader.ReadAsync(r => new SmsThreshold(r.GetInt32("Threshold"), r.GetBoolean("IsArmed")), ct).ConfigureAwait(false);
            return head.Count == 0 ? null : head[0] with { Rules = rules, Thresholds = thresholds };
        }, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public Task SaveSettingsAsync(int tenantId, SmsSettingsUpdate update, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return db.ExecuteNonQueryAsync(KbProcedures.SmsSettings.Save, new ParameterBuilder()
            .Int("@TenantId", tenantId).Bit("@RemindersEnabled", update.RemindersEnabled).Bit("@ConfirmationsEnabled", update.ConfirmationsEnabled)
            .Bit("@CancellationsEnabled", update.CancellationsEnabled).Bit("@ReschedulesEnabled", update.ReschedulesEnabled)
            .VarChar("@SenderId", update.SenderId, 11)
            .BigInt("@ActorUserId", actorUserId), cancellationToken);
    }

    public async Task<int> AddReminderRuleAsync(int tenantId, int leadMinutes, long actorUserId, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.SmsReminderRule.Add, r => r.GetInt32("SmsReminderRuleId"), new ParameterBuilder()
            .Int("@TenantId", tenantId).Int("@LeadMinutes", leadMinutes).BigInt("@ActorUserId", actorUserId), cancellationToken).ConfigureAwait(false);

    public Task RemoveReminderRuleAsync(int tenantId, int ruleId, long actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsReminderRule.Remove, new ParameterBuilder()
            .Int("@TenantId", tenantId).Int("@SmsReminderRuleId", ruleId).BigInt("@ActorUserId", actorUserId), cancellationToken);

    public Task SetThresholdsAsync(int tenantId, string thresholds, long actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsBalanceNotification.SetThresholds, new ParameterBuilder()
            .Int("@TenantId", tenantId).VarChar("@Thresholds", thresholds.Length > 100 ? thresholds[..100] : thresholds, 100).BigInt("@ActorUserId", actorUserId),
            cancellationToken);

    public Task<IReadOnlyList<SmsTemplate>> ListTemplatesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.NotificationTemplate.ListForTenant, r => new SmsTemplate(
            r.GetString("Kind"), r.GetString("Culture"), r.GetString("Body"), r.GetString("DefaultBody"), r.GetBoolean("IsCustom")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public Task SaveTemplateAsync(int tenantId, string kind, string culture, string? body, long actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.NotificationTemplate.Save, new ParameterBuilder()
            .Int("@TenantId", tenantId).VarChar("@Kind", kind, 30).VarChar("@Culture", culture, 10).NVarChar("@Body", body, 1000).BigInt("@ActorUserId", actorUserId),
            cancellationToken);

    public Task ConfigureAutoTopUpAsync(int tenantId, AutoTopUpUpdate update, string consentVersion, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return db.ExecuteNonQueryAsync(KbProcedures.SmsAutoTopUp.Configure, new ParameterBuilder()
            .Int("@TenantId", tenantId).Bit("@Enabled", update.Enabled).Int("@Threshold", update.Threshold).VarChar("@PackageCode", update.PackageCode, 30)
            .Decimal("@MonthlyLimit", update.MonthlyLimit, 10, 2).TinyInt("@MaxPerMonth", update.MaxPerMonth is { } max ? (byte)Math.Clamp(max, 0, 255) : null)
            .Bit("@Notify", update.Notify).VarChar("@ConsentVersion", consentVersion, 20).BigInt("@ActorUserId", actorUserId), cancellationToken);
    }

    public async Task<int?> SetAutoTopUpPaymentMethodAsync(string stripeCustomerId, string paymentMethodId, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync(KbProcedures.SmsAutoTopUp.SetPaymentMethod, r => r.GetInt32("TenantId"), new ParameterBuilder()
            .VarChar("@StripeCustomerId", stripeCustomerId, 100).VarChar("@StripePaymentMethodId", paymentMethodId, 100), cancellationToken).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    public Task<IReadOnlyList<AutoTopUpStart>> BeginAutoTopUpsAsync(int batchSize, int? onlyTenantId = null, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsAutoTopUp.Begin, r => new AutoTopUpStart(
            r.GetInt32("TenantId"), r.GetInt64("SmsCreditPurchaseId"), r.GetInt32("Credits"), r.GetDecimal("Amount"), r.GetString("CurrencyCode"),
            r.GetString("StripeCustomerId"), r.GetString("StripePaymentMethodId")), new ParameterBuilder().Int("@BatchSize", batchSize).Int("@OnlyTenantId", onlyTenantId), cancellationToken);

    public Task AbandonPurchaseAsync(int tenantId, long purchaseId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsCreditPurchase.Abandon, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@SmsCreditPurchaseId", purchaseId),
            cancellationToken);

    public Task SetPurchasePaymentIntentAsync(int tenantId, long purchaseId, string paymentIntentId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SmsCreditPurchase.SetPaymentIntent, new ParameterBuilder()
            .Int("@TenantId", tenantId).BigInt("@SmsCreditPurchaseId", purchaseId).VarChar("@StripePaymentIntentId", paymentIntentId, 100), cancellationToken);

    public Task<SmsCreditCompletion?> CompletePaymentIntentAsync(string paymentIntentId, decimal amount, string currencyCode, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.SmsCreditPurchase.CompletePaymentIntent, r => new SmsCreditCompletion(
            r.GetInt32("TenantId"), r.GetInt64("SmsCreditPurchaseId"), r.GetInt32("Credits"), r.GetBoolean("IsNew")), new ParameterBuilder()
            .VarChar("@StripePaymentIntentId", paymentIntentId, 100).Decimal("@AmountPaid", amount, 10, 2).Char("@CurrencyCode", currencyCode, 3), cancellationToken);

    public async Task<bool?> FailPaymentIntentAsync(string paymentIntentId, string reason, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync(KbProcedures.SmsCreditPurchase.FailPaymentIntent, r => r.GetBoolean("Changed"), new ParameterBuilder()
            .VarChar("@StripePaymentIntentId", paymentIntentId, 100).VarChar("@Reason", reason.Length > 50 ? reason[..50] : reason, 50), cancellationToken).ConfigureAwait(false);
        return rows.Count == 0 ? null : rows[0];
    }

    private static int? ReadByte(DbRecord record, string name) => record.IsNull(name) ? null : record.GetByte(name);
}
