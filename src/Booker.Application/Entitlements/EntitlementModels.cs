namespace Booker.Application.Entitlements;

/// <summary>
/// The subscription features (PRICING §2). Code asks whether a feature is on or what a limit is, never which plan a
/// business is on (spec §22).
/// </summary>
public static class FeatureKeys
{
    public const string MaximumStaff = nameof(MaximumStaff);
    public const string MonthlyAppointments = nameof(MonthlyAppointments);
    public const string MaximumLocations = nameof(MaximumLocations);
    public const string MaximumBookableResources = nameof(MaximumBookableResources);
    public const string PublicOnlineBooking = nameof(PublicOnlineBooking);
    public const string AllDiaryViews = nameof(AllDiaryViews);
    public const string ResourceScheduling = nameof(ResourceScheduling);

    /// <summary>The limits on things a business has (staff, locations, resources), counted as they are now.</summary>
    public static readonly IReadOnlyList<string> CountLimits = [MaximumStaff, MaximumLocations, MaximumBookableResources];
}

/// <summary>One feature's value for a business: on or off, or a limit (null = unlimited, subject to fair use).</summary>
public sealed record EntitlementValue(string FeatureKey, bool IsLimit, bool Enabled, int? Limit, bool IsOverride);

/// <summary>Everything a business is entitled to now.</summary>
public sealed record EntitlementSet(
    int TenantId, string PlanCode, bool IsFallback, string? StatusCode, DateTime? CurrentPeriodEndUtc, bool CancelAtPeriodEnd, DateTime? GraceEndsUtc,
    IReadOnlyDictionary<string, EntitlementValue> Features)
{
    /// <summary>A feature the business does not have (or an unknown key) is off.</summary>
    public bool IsEnabled(string featureKey) => Features.TryGetValue(featureKey, out var value) && !value.IsLimit && value.Enabled;

    /// <summary>The limit, or null when unlimited. An unknown limit is zero.</summary>
    public int? Limit(string featureKey) => Features.TryGetValue(featureKey, out var value) && value.IsLimit ? value.Limit : 0;
}

/// <summary>Whether <see cref="Requested"/> more fit within a limit.</summary>
public sealed record LimitCheck(string FeatureKey, int? Limit, int Used, int Requested)
{
    public bool Allowed => Limit is not { } limit || Used + Requested <= limit;

    public int? Remaining => Limit is { } limit ? Math.Max(0, limit - Used) : null;
}

/// <summary>Usage of one limit.</summary>
public sealed record UsageItem(string FeatureKey, int Used, int? Limit)
{
    public bool IsOver => Limit is { } limit && Used > limit;

    public bool IsAtLimit => Limit is { } limit && Used >= limit;
}

/// <summary>A business's usage of every limit (PRICING §4): appointments created this month and what it has now.</summary>
public sealed record UsageSummary(DateOnly PeriodStartLocalDate, IReadOnlyList<UsageItem> Items)
{
    public UsageItem? this[string featureKey] => Items.FirstOrDefault(i => i.FeatureKey == featureKey);

    /// <summary>Staff, locations or resources above the plan's limit (after a downgrade).</summary>
    public IReadOnlyList<UsageItem> OverLimits => [.. Items.Where(i => i.IsOver)];
}

/// <summary>A new current subscription for a business (Stripe fills these from Phase 10).</summary>
public sealed record SubscriptionChange(
    int TenantId, string PlanCode, string StatusCode = SubscriptionStatus.Active, DateTime? CurrentPeriodEndUtc = null, DateTime? GraceEndsUtc = null,
    string EventType = "PlanChanged", string? Detail = null, long? ActorUserId = null);

public static class SubscriptionStatus
{
    public const string Active = nameof(Active);
    public const string Trialing = nameof(Trialing);
    public const string PastDue = nameof(PastDue);
    public const string GracePeriod = nameof(GracePeriod);
    public const string Canceled = nameof(Canceled);
    public const string Incomplete = nameof(Incomplete);
}

/// <summary>A business's own value for one feature, replacing its plan's until it expires.</summary>
public sealed record EntitlementOverride(
    int TenantId, string FeatureKey, bool? Enabled, int? Limit, string Reason, DateTime? ExpiresUtc = null, long? ActorUserId = null);

public sealed record PricingPlan(short PlanId, string Code, bool IsRecommended, IReadOnlyList<PricingPrice> Prices, IReadOnlyList<PricingFeature> Features);

public sealed record PricingPrice(string CurrencyCode, string BillingInterval, decimal Amount);

public sealed record PricingFeature(string FeatureKey, bool IsLimit, bool Enabled, int? Limit);

public interface ISubscriptionRepository
{
    Task<EntitlementSet> GetEntitlementsAsync(int tenantId, CancellationToken cancellationToken = default);

    /// <summary>Counts usage of a monthly limit in the caller's transaction; refused when it would go over (Subscription.LimitReached.*).</summary>
    Task ConsumeAsync(int tenantId, string featureKey, DateOnly periodStartLocalDate, int count = 1, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, int>> GetUsageAsync(int tenantId, DateOnly periodStartLocalDate, CancellationToken cancellationToken = default);

    Task ChangePlanAsync(SubscriptionChange change, CancellationToken cancellationToken = default);

    /// <summary>Applies the staff and resource limits after a downgrade; returns how many records were made not bookable.</summary>
    Task<IReadOnlyDictionary<string, int>> RemediateAsync(int tenantId, long? actorUserId, CancellationToken cancellationToken = default);

    Task SaveOverrideAsync(EntitlementOverride value, CancellationToken cancellationToken = default);

    Task DeleteOverrideAsync(int tenantId, string featureKey, long? actorUserId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PricingPlan>> ListPublicPlansAsync(CancellationToken cancellationToken = default);
}
