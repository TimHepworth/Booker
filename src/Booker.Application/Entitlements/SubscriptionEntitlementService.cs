using Booker.Application.Configuration;
using Booker.Application.Tenancy;
using Booker.Domain.Booking;
using Booker.Domain.Exceptions;
using Microsoft.Extensions.Caching.Memory;

namespace Booker.Application.Entitlements;

/// <summary>What a business's subscription includes (ARCHITECTURE §9.2). Callers pass the business id from the server.</summary>
public interface ISubscriptionEntitlementService
{
    Task<EntitlementSet> GetAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<bool> IsEnabledAsync(int tenantId, string featureKey, CancellationToken cancellationToken = default);

    Task<LimitCheck> CheckLimitAsync(int tenantId, string featureKey, int requested = 1, CancellationToken cancellationToken = default);

    Task<UsageSummary> GetUsageAsync(int tenantId, CancellationToken cancellationToken = default);

    /// <summary>Forgets the cached entitlements and configuration, after the plan or an override changes.</summary>
    void Evict(int tenantId);

    /// <summary>
    /// Forgets every business's cached entitlements on this server, after a platform administrator changes what a
    /// plan includes. Other servers pick the change up when their entries expire (<see cref="SubscriptionEntitlementService.CacheLifetime"/>).
    /// </summary>
    void EvictAll();
}

/// <summary>
/// Reads entitlements through <see cref="ISubscriptionRepository"/> and caches them per business for
/// <see cref="CacheLifetime"/>. Limits are enforced in the database, in the same transaction as the change; the
/// checks here only decide what the screens offer.
/// </summary>
public sealed class SubscriptionEntitlementService(
    ISubscriptionRepository repository, ITenantRepository tenants, IMemoryCache cache, TimeProvider clock) : ISubscriptionEntitlementService
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(5);

    public static string CacheKey(int tenantId) => "kb:entitlements:" + tenantId;

    private const string ResetKey = "kb:entitlements:reset";

    public async Task<EntitlementSet> GetAsync(int tenantId, CancellationToken cancellationToken = default)
    {
        var key = CacheKey(tenantId);
        if (cache.TryGetValue(key, out EntitlementSet? cached) && cached is not null)
        {
            return cached;
        }

        var set = await repository.GetEntitlementsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        // A grace period that runs out changes the plan without any write, so the cache never outlives it.
        var lifetime = set.GraceEndsUtc is { } ends && ends > clock.GetUtcNow().UtcDateTime && ends - clock.GetUtcNow().UtcDateTime < CacheLifetime
            ? ends - clock.GetUtcNow().UtcDateTime
            : CacheLifetime;
        var options = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = lifetime };
        options.AddExpirationToken(new Microsoft.Extensions.Primitives.CancellationChangeToken(ResetSource().Token));
        cache.Set(key, set, options);
        return set;
    }

    public async Task<bool> IsEnabledAsync(int tenantId, string featureKey, CancellationToken cancellationToken = default) =>
        (await GetAsync(tenantId, cancellationToken).ConfigureAwait(false)).IsEnabled(featureKey);

    public async Task<LimitCheck> CheckLimitAsync(int tenantId, string featureKey, int requested = 1, CancellationToken cancellationToken = default)
    {
        var usage = await GetUsageAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var item = usage[featureKey] ?? throw new DomainValidationException("Subscription.UnknownFeature");
        return new LimitCheck(featureKey, item.Limit, item.Used, requested);
    }

    public async Task<UsageSummary> GetUsageAsync(int tenantId, CancellationToken cancellationToken = default)
    {
        var entitlements = await GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var period = await PeriodStartAsync(tenants, clock, tenantId, cancellationToken).ConfigureAwait(false);
        var used = await repository.GetUsageAsync(tenantId, period, cancellationToken).ConfigureAwait(false);
        return new UsageSummary(period, [.. new[] { FeatureKeys.MonthlyAppointments }.Concat(FeatureKeys.CountLimits)
            .Select(k => new UsageItem(k, used.GetValueOrDefault(k), entitlements.Limit(k)))]);
    }

    public void Evict(int tenantId)
    {
        cache.Remove(CacheKey(tenantId));
        cache.Remove(ConfigurationResolver.CacheKey(tenantId));
    }

    public void EvictAll()
    {
        // Not disposed: a request may still be reading its token. Cancelled sources hold nothing else.
        var previous = ResetSource();
        cache.Remove(ResetKey);
        previous.Cancel();
    }

    /// <summary>One token shared by every cached entry; cancelling it expires them all.</summary>
    private CancellationTokenSource ResetSource() =>
        cache.GetOrCreate(ResetKey, entry =>
        {
            entry.Priority = CacheItemPriority.NeverRemove;
            return new CancellationTokenSource();
        })!;

    /// <summary>The first day of the current month in the business's time zone (PRICING §4).</summary>
    public static async Task<DateOnly> PeriodStartAsync(ITenantRepository tenants, TimeProvider clock, int tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        ArgumentNullException.ThrowIfNull(clock);
        var tenant = await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        return PeriodStart(clock.GetUtcNow().UtcDateTime, tenant.TimeZoneId);
    }

    public static DateOnly PeriodStart(DateTime utcNow, string timeZoneId)
    {
        var local = BookingClock.ToLocal(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), timeZoneId);
        return new DateOnly(local.Year, local.Month, 1);
    }
}
