namespace Booker.Application.Administration;

public sealed record PlatformStatistics(
    int Businesses,
    int ActiveBusinesses,
    int NewBusinesses,
    int Users,
    int Bookings,
    int OnlineBookings,
    int SmsSent,
    int SmsSegments,
    int SmsCreditsHeld,
    int PaidSubscriptions,
    int SubscriptionsAtRisk,
    int WebhookFailures,
    int NotificationFailures,
    IReadOnlyList<PlanCount> BusinessesByPlan);

public sealed record PlanCount(string PlanCode, int Businesses);

public sealed record AdminBusinessRow(
    int TenantId,
    string Slug,
    string DisplayName,
    string StatusCode,
    string CurrencyCode,
    DateTime CreatedUtc,
    string PlanCode,
    string? SubscriptionStatus,
    int SmsCredits,
    string? OwnerEmail,
    int AppointmentCount);

public sealed record AdminBusiness(
    int TenantId,
    Guid PublicId,
    string Slug,
    string DisplayName,
    string TimeZoneId,
    string DefaultCulture,
    string CurrencyCode,
    string StatusCode,
    int OnboardingStep,
    DateTime CreatedUtc,
    string? IndustryCode,
    string? TemplateCode,
    int? TemplateVersion,
    string PlanCode,
    bool IsFallbackPlan,
    string? SubscriptionStatus,
    DateTime? CurrentPeriodEndUtc,
    bool? CancelAtPeriodEnd,
    DateTime? GraceEndsUtc,
    string? StripeCustomerId,
    string? StripeSubscriptionId,
    int SmsAvailable,
    int SmsReserved,
    int SmsPurchased,
    int SmsConsumed,
    IReadOnlyList<AdminMember> Members,
    IReadOnlyList<AdminOverride> Overrides,
    IReadOnlyList<AdminSubscriptionEvent> Events);

public sealed record AdminMember(long UserId, string? Email, string? DisplayName, string RoleCode, string StatusCode);

public sealed record AdminOverride(string FeatureKey, string ValueType, bool? BoolValue, int? LimitValue, string Reason, DateTime? ExpiresUtc, DateTime CreatedUtc);

public sealed record AdminSubscriptionEvent(string EventType, string? FromPlanCode, string? ToPlanCode, string? Detail, DateTime CreatedUtc);

public sealed record AdminPlan(
    short PlanId, string Code, short SortOrder, bool IsPublic, bool IsRecommended, bool IsDefaultForNewTenants, bool IsActive, int Businesses);

public sealed record AdminFeature(string FeatureKey, string ValueType, short SortOrder, bool IsVisibleOnPricing)
{
    public bool IsLimit => ValueType == "Limit";
}

public sealed record AdminPlanFeature(short PlanId, string FeatureKey, bool? BoolValue, int? LimitValue);

public sealed record AdminPlanPrice(
    int PlanPriceId, short PlanId, string CurrencyCode, string BillingInterval, decimal Amount, string? StripeProductId, string? StripePriceId,
    bool IsActive, bool IsLegacy, DateTime ValidFromUtc, int Subscribers);

/// <summary>The subscription configuration: plans, features, entitlement values and prices (spec §21).</summary>
public sealed record PlanCatalog(
    IReadOnlyList<AdminPlan> Plans, IReadOnlyList<AdminFeature> Features, IReadOnlyList<AdminPlanFeature> Values, IReadOnlyList<AdminPlanPrice> Prices)
{
    public AdminPlanFeature? Value(short planId, string featureKey) => Values.FirstOrDefault(v => v.PlanId == planId && v.FeatureKey == featureKey);
}

public sealed record PlanSettings(string PlanCode, short SortOrder, bool IsPublic, bool IsRecommended, bool IsDefaultForNewTenants);

public sealed record PlanFeatureValue(string PlanCode, string FeatureKey, bool? BoolValue, int? LimitValue);

public sealed record NewPlanPrice(string PlanCode, string CurrencyCode, string BillingInterval, decimal Amount, string StripePriceId, string? StripeProductId);

public sealed record AdminSmsPackage(
    short PackageId, string Code, int Credits, short SortOrder, bool IsVisible, bool IsAvailable, bool IsRecommended, int Sold);

public sealed record AdminSmsPackagePrice(
    int PriceId, short PackageId, string CurrencyCode, decimal Amount, string? StripeProductId, string? StripePriceId, bool IsActive, DateTime CreatedUtc);

public sealed record SmsPackageCatalog(IReadOnlyList<AdminSmsPackage> Packages, IReadOnlyList<AdminSmsPackagePrice> Prices);

public sealed record SmsPackageSettings(string Code, int Credits, short SortOrder, bool IsVisible, bool IsAvailable, bool IsRecommended);

public sealed record NewSmsPackagePrice(string Code, string CurrencyCode, decimal Amount, string StripePriceId, string? StripeProductId);

public sealed record AdminCategory(short CategoryId, string Code, short SortOrder, bool IsActive, int Industries);

public sealed record AdminIndustry(
    short IndustryId, string Code, string CategoryCode, short SortOrder, bool IsActive, string? TemplateCode, int? CurrentPublishedVersionId, int Businesses);

public sealed record AdminTemplateVersion(
    int TemplateVersionId, string TemplateCode, int VersionNumber, string SchemaVersion, string StatusCode, DateTime CreatedUtc,
    DateTime? PublishedUtc, DateTime? RetiredUtc, bool IsCurrent, int Businesses);

/// <summary>Categories, industries and template versions (spec §32).</summary>
public sealed record IndustryCatalog(IReadOnlyList<AdminCategory> Categories, IReadOnlyList<AdminIndustry> Industries, IReadOnlyList<AdminTemplateVersion> Versions);

public sealed record AdminWebhookEvent(
    long Id, string StripeEventId, string Endpoint, string EventType, string? ObjectType, string? ObjectId, DateTime EventCreatedUtc, DateTime ReceivedUtc,
    string ProcessingStatus, int Attempts, DateTime NextAttemptUtc, string? LastError, DateTime? ProcessedUtc);

public sealed record AdminNotificationFailure(
    long Id, int TenantId, string BusinessName, string Kind, string Channel, string StatusCode, string? Reason, int Attempts, string? LastError,
    DateTime CreatedUtc, DateTime? CompletedUtc, string? SmsStatus, string? SmsErrorCode);

public sealed record AdminSmsUsage(
    int TenantId, string BusinessName, int AvailableCredits, int ReservedCredits, int LifetimePurchased, int LifetimeConsumed, int MessagesSince, int SegmentsSince);

public sealed record AdminTransaction(
    string Kind, int TenantId, string BusinessName, string? Reference, string StatusCode, decimal Amount, string CurrencyCode, decimal RefundedAmount, DateTime CreatedUtc);

public sealed record AdminAuditEntry(
    long Id, int? TenantId, string? BusinessName, long? ActorUserId, string? ActorEmail, string ActorKind, string Action, string EntityType,
    string? EntityId, string? DetailsJson, DateTime CreatedUtc);

public sealed record AuditQuery(int? TenantId = null, string? ActionPrefix = null, long? BeforeId = null, int Take = 100);

public interface IAdministrationRepository
{
    Task<PlatformStatistics> GetStatisticsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminBusinessRow>> ListBusinessesAsync(string? search, int take, CancellationToken cancellationToken = default);

    Task<AdminBusiness?> GetBusinessAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<PlanCatalog> GetPlansAsync(CancellationToken cancellationToken = default);

    Task UpdatePlanAsync(PlanSettings settings, long actorUserId, CancellationToken cancellationToken = default);

    Task SavePlanFeatureAsync(PlanFeatureValue value, long actorUserId, CancellationToken cancellationToken = default);

    Task<int> AddPlanPriceAsync(NewPlanPrice price, long actorUserId, CancellationToken cancellationToken = default);

    Task<SmsPackageCatalog> GetSmsPackagesAsync(CancellationToken cancellationToken = default);

    Task SaveSmsPackageAsync(SmsPackageSettings settings, long actorUserId, CancellationToken cancellationToken = default);

    Task AddSmsPackagePriceAsync(NewSmsPackagePrice price, long actorUserId, CancellationToken cancellationToken = default);

    Task<IndustryCatalog> GetIndustriesAsync(CancellationToken cancellationToken = default);

    Task SetIndustryActiveAsync(string code, bool isActive, long actorUserId, CancellationToken cancellationToken = default);

    Task SetCategoryActiveAsync(string code, bool isActive, long actorUserId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminWebhookEvent>> ListWebhookEventsAsync(bool failuresOnly, int take, CancellationToken cancellationToken = default);

    Task RequeueWebhookEventAsync(long id, long actorUserId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminNotificationFailure>> ListNotificationFailuresAsync(int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminSmsUsage>> ListSmsUsageAsync(DateTime sinceUtc, int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminTransaction>> ListTransactionsAsync(string? kind, int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminAuditEntry>> ListAuditAsync(AuditQuery query, CancellationToken cancellationToken = default);

    /// <summary>Makes the user with this email a platform administrator; false when they already were one.</summary>
    Task<bool> GrantPlatformAdministratorAsync(string normalizedEmail, CancellationToken cancellationToken = default);
}
