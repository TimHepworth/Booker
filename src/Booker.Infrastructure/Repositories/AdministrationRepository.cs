using Booker.Application.Administration;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

/// <summary>Platform administration (spec §32). Every change is one audited stored procedure.</summary>
public sealed class AdministrationRepository(IDatabaseExecutor db) : IAdministrationRepository
{
    public Task<PlatformStatistics> GetStatisticsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.PlatformStatistics.Get, async (reader, ct) =>
        {
            var totals = await reader.ReadAsync(r => (
                Businesses: r.GetInt32("Businesses"), Active: r.GetInt32("ActiveBusinesses"), New: r.GetInt32("NewBusinesses"), Users: r.GetInt32("Users"),
                Bookings: r.GetInt32("Bookings"), Online: r.GetInt32("OnlineBookings"), Sms: r.GetInt32("SmsSent"), Segments: r.GetInt32("SmsSegments"),
                Held: r.GetInt32("SmsCreditsHeld"), Paid: r.GetInt32("PaidSubscriptions"), AtRisk: r.GetInt32("SubscriptionsAtRisk"),
                Webhooks: r.GetInt32("WebhookFailures"), Notifications: r.GetInt32("NotificationFailures")), ct).ConfigureAwait(false);
            var plans = await reader.ReadAsync(r => new PlanCount(r.GetString("PlanCode"), r.GetInt32("Businesses")), ct).ConfigureAwait(false);
            var t = totals[0];
            return new PlatformStatistics(t.Businesses, t.Active, t.New, t.Users, t.Bookings, t.Online, t.Sms, t.Segments, t.Held, t.Paid, t.AtRisk,
                t.Webhooks, t.Notifications, plans);
        }, new ParameterBuilder().DateTime2("@SinceUtc", sinceUtc), cancellationToken);

    public Task<IReadOnlyList<AdminBusinessRow>> ListBusinessesAsync(string? search, int take, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Tenant.ListForAdmin, r => new AdminBusinessRow(
            r.GetInt32("TenantId"), r.GetString("Slug"), r.GetString("DisplayName"), r.GetString("StatusCode"), r.GetString("CurrencyCode"),
            r.GetUtcDateTime("CreatedUtc"), r.GetString("PlanCode"), r.GetNullableString("SubscriptionStatus"), r.GetInt32("SmsCredits"),
            r.GetNullableString("OwnerEmail"), r.GetInt32("AppointmentCount")),
            new ParameterBuilder().NVarChar("@Search", search, 200).Int("@Take", take), cancellationToken);

    public Task<AdminBusiness?> GetBusinessAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Tenant.GetForAdmin, async (reader, ct) =>
        {
            var head = await reader.ReadSingleOrDefaultAsync(r => new AdminBusiness(
                r.GetInt32("TenantId"), r.GetGuid("PublicId"), r.GetString("Slug"), r.GetString("DisplayName"), r.GetString("TimeZoneId"),
                r.GetString("DefaultCulture"), r.GetString("CurrencyCode"), r.GetString("StatusCode"), r.GetByte("OnboardingStep"), r.GetUtcDateTime("CreatedUtc"),
                r.GetNullableString("IndustryCode"), r.GetNullableString("TemplateCode"), r.GetNullableInt32("TemplateVersion"), r.GetString("PlanCode"),
                r.GetBoolean("IsFallback"), r.GetNullableString("SubscriptionStatus"), r.GetNullableUtcDateTime("CurrentPeriodEndUtc"),
                r.GetNullableBoolean("CancelAtPeriodEnd"), r.GetNullableUtcDateTime("GraceEndsUtc"), r.GetNullableString("StripeCustomerId"),
                r.GetNullableString("StripeSubscriptionId"), r.GetInt32("SmsAvailable"), r.GetInt32("SmsReserved"), r.GetInt32("SmsPurchased"),
                r.GetInt32("SmsConsumed"), [], [], []), ct).ConfigureAwait(false);
            var members = await reader.ReadAsync(r => new AdminMember(
                r.GetInt64("UserId"), r.GetNullableString("Email"), r.GetNullableString("DisplayName"), r.GetString("RoleCode"), r.GetString("StatusCode")), ct).ConfigureAwait(false);
            var overrides = await reader.ReadAsync(r => new AdminOverride(
                r.GetString("FeatureKey"), r.GetString("ValueType"), r.GetNullableBoolean("BoolValue"), r.GetNullableInt32("LimitValue"), r.GetString("Reason"),
                r.GetNullableUtcDateTime("ExpiresUtc"), r.GetUtcDateTime("CreatedUtc")), ct).ConfigureAwait(false);
            var events = await reader.ReadAsync(r => new AdminSubscriptionEvent(
                r.GetString("EventType"), r.GetNullableString("FromPlanCode"), r.GetNullableString("ToPlanCode"), r.GetNullableString("Detail"),
                r.GetUtcDateTime("CreatedUtc")), ct).ConfigureAwait(false);
            return head is null ? null : head with { Members = members, Overrides = overrides, Events = events };
        }, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public Task<PlanCatalog> GetPlansAsync(CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.SubscriptionPlan.ListForAdmin, async (reader, ct) =>
        {
            var plans = await reader.ReadAsync(r => new AdminPlan(
                r.GetInt16("PlanId"), r.GetString("Code"), r.GetInt16("SortOrder"), r.GetBoolean("IsPublic"), r.GetBoolean("IsRecommended"),
                r.GetBoolean("IsDefaultForNewTenants"), r.GetBoolean("IsActive"), r.GetInt32("Businesses")), ct).ConfigureAwait(false);
            var features = await reader.ReadAsync(r => new AdminFeature(
                r.GetString("FeatureKey"), r.GetString("ValueType"), r.GetInt16("SortOrder"), r.GetBoolean("IsVisibleOnPricing")), ct).ConfigureAwait(false);
            var values = await reader.ReadAsync(r => new AdminPlanFeature(
                r.GetInt16("PlanId"), r.GetString("FeatureKey"), r.GetNullableBoolean("BoolValue"), r.GetNullableInt32("LimitValue")), ct).ConfigureAwait(false);
            var prices = await reader.ReadAsync(r => new AdminPlanPrice(
                r.GetInt32("PlanPriceId"), r.GetInt16("PlanId"), r.GetString("CurrencyCode"), r.GetString("BillingInterval"), r.GetDecimal("Amount"),
                r.GetNullableString("StripeProductId"), r.GetNullableString("StripePriceId"), r.GetBoolean("IsActive"), r.GetBoolean("IsLegacy"),
                r.GetUtcDateTime("ValidFromUtc"), r.GetInt32("Subscribers")), ct).ConfigureAwait(false);
            return new PlanCatalog(plans, features, values, prices);
        }, null, cancellationToken);

    public Task UpdatePlanAsync(PlanSettings settings, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return db.ExecuteNonQueryAsync(KbProcedures.SubscriptionPlan.Update, new ParameterBuilder()
            .VarChar("@PlanCode", settings.PlanCode, 30).SmallInt("@SortOrder", settings.SortOrder).Bit("@IsPublic", settings.IsPublic)
            .Bit("@IsRecommended", settings.IsRecommended).Bit("@IsDefaultForNewTenants", settings.IsDefaultForNewTenants).BigInt("@ActorUserId", actorUserId),
            cancellationToken);
    }

    public Task SavePlanFeatureAsync(PlanFeatureValue value, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return db.ExecuteNonQueryAsync(KbProcedures.SubscriptionPlanFeature.Save, new ParameterBuilder()
            .VarChar("@PlanCode", value.PlanCode, 30).VarChar("@FeatureKey", value.FeatureKey, 50).Bit("@BoolValue", value.BoolValue)
            .Int("@LimitValue", value.LimitValue).BigInt("@ActorUserId", actorUserId), cancellationToken);
    }

    public async Task<int> AddPlanPriceAsync(NewPlanPrice price, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(price);
        return await db.QuerySingleAsync(KbProcedures.SubscriptionPlanPrice.Add, r => r.GetInt32("PlanPriceId"), new ParameterBuilder()
            .VarChar("@PlanCode", price.PlanCode, 30).Char("@CurrencyCode", price.CurrencyCode, 3).VarChar("@BillingInterval", price.BillingInterval, 5)
            .Decimal("@Amount", price.Amount, 10, 2).VarChar("@StripePriceId", price.StripePriceId, 100).VarChar("@StripeProductId", price.StripeProductId, 100)
            .BigInt("@ActorUserId", actorUserId), cancellationToken).ConfigureAwait(false);
    }

    public Task<SmsPackageCatalog> GetSmsPackagesAsync(CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.SmsCreditPackage.ListForAdmin, async (reader, ct) =>
        {
            var packages = await reader.ReadAsync(r => new AdminSmsPackage(
                r.GetInt16("SmsCreditPackageId"), r.GetString("Code"), r.GetInt32("Credits"), r.GetInt16("SortOrder"), r.GetBoolean("IsVisible"),
                r.GetBoolean("IsAvailable"), r.GetBoolean("IsRecommended"), r.GetInt32("Sold")), ct).ConfigureAwait(false);
            var prices = await reader.ReadAsync(r => new AdminSmsPackagePrice(
                r.GetInt32("SmsCreditPackagePriceId"), r.GetInt16("SmsCreditPackageId"), r.GetString("CurrencyCode"), r.GetDecimal("Amount"),
                r.GetNullableString("StripeProductId"), r.GetNullableString("StripePriceId"), r.GetBoolean("IsActive"), r.GetUtcDateTime("CreatedUtc")), ct)
                .ConfigureAwait(false);
            return new SmsPackageCatalog(packages, prices);
        }, null, cancellationToken);

    public Task SaveSmsPackageAsync(SmsPackageSettings settings, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return db.ExecuteNonQueryAsync(KbProcedures.SmsCreditPackage.Save, new ParameterBuilder()
            .VarChar("@Code", settings.Code, 30).Int("@Credits", settings.Credits).SmallInt("@SortOrder", settings.SortOrder).Bit("@IsVisible", settings.IsVisible)
            .Bit("@IsAvailable", settings.IsAvailable).Bit("@IsRecommended", settings.IsRecommended).BigInt("@ActorUserId", actorUserId), cancellationToken);
    }

    public Task AddSmsPackagePriceAsync(NewSmsPackagePrice price, long actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(price);
        return db.ExecuteNonQueryAsync(KbProcedures.SmsCreditPackagePrice.Add, new ParameterBuilder()
            .VarChar("@Code", price.Code, 30).Char("@CurrencyCode", price.CurrencyCode, 3).Decimal("@Amount", price.Amount, 10, 2)
            .VarChar("@StripePriceId", price.StripePriceId, 100).VarChar("@StripeProductId", price.StripeProductId, 100).BigInt("@ActorUserId", actorUserId),
            cancellationToken);
    }

    public Task<IndustryCatalog> GetIndustriesAsync(CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.TemplateCatalog.ListForAdmin, async (reader, ct) =>
        {
            var categories = await reader.ReadAsync(r => new AdminCategory(
                r.GetInt16("BusinessCategoryId"), r.GetString("Code"), r.GetInt16("SortOrder"), r.GetBoolean("IsActive"), r.GetInt32("Industries")), ct)
                .ConfigureAwait(false);
            var industries = await reader.ReadAsync(r => new AdminIndustry(
                r.GetInt16("IndustryId"), r.GetString("Code"), r.GetString("CategoryCode"), r.GetInt16("SortOrder"), r.GetBoolean("IsActive"),
                r.GetNullableString("TemplateCode"), r.GetNullableInt32("CurrentPublishedVersionId"), r.GetInt32("Businesses")), ct).ConfigureAwait(false);
            var versions = await reader.ReadAsync(r => new AdminTemplateVersion(
                r.GetInt32("TemplateVersionId"), r.GetString("TemplateCode"), r.GetInt32("VersionNumber"), r.GetString("SchemaVersion"), r.GetString("StatusCode"),
                r.GetUtcDateTime("CreatedUtc"), r.GetNullableUtcDateTime("PublishedUtc"), r.GetNullableUtcDateTime("RetiredUtc"), r.GetBoolean("IsCurrent"),
                r.GetInt32("Businesses")), ct).ConfigureAwait(false);
            return new IndustryCatalog(categories, industries, versions);
        }, null, cancellationToken);

    public Task SetIndustryActiveAsync(string code, bool isActive, long actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.Industry.SetActive, new ParameterBuilder()
            .VarChar("@Code", code, 50).Bit("@IsActive", isActive).BigInt("@ActorUserId", actorUserId), cancellationToken);

    public Task SetCategoryActiveAsync(string code, bool isActive, long actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.BusinessCategory.SetActive, new ParameterBuilder()
            .VarChar("@Code", code, 50).Bit("@IsActive", isActive).BigInt("@ActorUserId", actorUserId), cancellationToken);

    public Task<IReadOnlyList<AdminWebhookEvent>> ListWebhookEventsAsync(bool failuresOnly, int take, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.StripeWebhookEvent.ListForAdmin, r => new AdminWebhookEvent(
            r.GetInt64("StripeWebhookEventId"), r.GetString("StripeEventId"), r.GetString("Endpoint"), r.GetString("EventType"), r.GetNullableString("ObjectType"),
            r.GetNullableString("ObjectId"), r.GetUtcDateTime("EventCreatedUtc"), r.GetUtcDateTime("ReceivedUtc"), r.GetString("ProcessingStatus"),
            r.GetInt32("Attempts"), r.GetUtcDateTime("NextAttemptUtc"), r.GetNullableString("LastError"), r.GetNullableUtcDateTime("ProcessedUtc")),
            new ParameterBuilder().Bit("@FailuresOnly", failuresOnly).Int("@Take", take), cancellationToken);

    public Task RequeueWebhookEventAsync(long id, long actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StripeWebhookEvent.Requeue, new ParameterBuilder()
            .BigInt("@StripeWebhookEventId", id).BigInt("@ActorUserId", actorUserId), cancellationToken);

    public Task<IReadOnlyList<AdminNotificationFailure>> ListNotificationFailuresAsync(int take, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.NotificationQueue.ListFailures, r => new AdminNotificationFailure(
            r.GetInt64("NotificationQueueId"), r.GetInt32("TenantId"), r.GetString("BusinessName"), r.GetString("Kind"), r.GetString("Channel"),
            r.GetString("StatusCode"), r.GetNullableString("Reason"), r.GetInt16("Attempts"), r.GetNullableString("LastError"), r.GetUtcDateTime("CreatedUtc"),
            r.GetNullableUtcDateTime("CompletedUtc"), r.GetNullableString("SmsStatus"), r.GetNullableString("SmsErrorCode")),
            new ParameterBuilder().Int("@Take", take), cancellationToken);

    public Task<IReadOnlyList<AdminSmsUsage>> ListSmsUsageAsync(DateTime sinceUtc, int take, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SmsWallet.ListForAdmin, r => new AdminSmsUsage(
            r.GetInt32("TenantId"), r.GetString("BusinessName"), r.GetInt32("AvailableCredits"), r.GetInt32("ReservedCredits"), r.GetInt32("LifetimePurchased"),
            r.GetInt32("LifetimeConsumed"), r.GetInt32("MessagesSince"), r.GetInt32("SegmentsSince")),
            new ParameterBuilder().DateTime2("@SinceUtc", sinceUtc).Int("@Take", take), cancellationToken);

    public Task<IReadOnlyList<AdminTransaction>> ListTransactionsAsync(string? kind, int take, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.PlatformTransaction.List, r => new AdminTransaction(
            r.GetString("Kind"), r.GetInt32("TenantId"), r.GetString("BusinessName"), r.GetNullableString("Reference"), r.GetString("StatusCode"),
            r.GetDecimal("Amount"), r.GetString("CurrencyCode"), r.GetDecimal("RefundedAmount"), r.GetUtcDateTime("CreatedUtc")),
            new ParameterBuilder().VarChar("@Kind", kind, 20).Int("@Take", take), cancellationToken);

    public Task<IReadOnlyList<AdminAuditEntry>> ListAuditAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return db.QueryAsync(KbProcedures.AuditLog.List, r => new AdminAuditEntry(
            r.GetInt64("AuditLogId"), r.GetNullableInt32("TenantId"), r.GetNullableString("BusinessName"), r.GetNullableInt64("ActorUserId"),
            r.GetNullableString("ActorEmail"), r.GetString("ActorKind"), r.GetString("Action"), r.GetString("EntityType"), r.GetNullableString("EntityId"),
            r.GetNullableString("DetailsJson"), r.GetUtcDateTime("CreatedUtc")),
            new ParameterBuilder().Int("@TenantId", query.TenantId).VarChar("@ActionPrefix", query.ActionPrefix, 100).BigInt("@BeforeId", query.BeforeId)
            .Int("@Take", query.Take), cancellationToken);
    }

    public async Task<bool> GrantPlatformAdministratorAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.PlatformAdministrator.Grant, r => r.GetBoolean("WasGranted"),
            new ParameterBuilder().NVarChar("@NormalizedEmail", normalizedEmail, 256), cancellationToken).ConfigureAwait(false);
}
