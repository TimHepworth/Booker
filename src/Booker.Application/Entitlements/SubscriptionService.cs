namespace Booker.Application.Entitlements;

/// <summary>
/// Changes a business's subscription and per-business exceptions (platform operations; the Stripe webhooks call
/// <see cref="ChangePlanAsync"/> from Phase 10). After every change the new limits are applied without deleting
/// anything (PRICING §5) and the cached entitlements and configuration are dropped.
/// </summary>
public sealed class SubscriptionService(ISubscriptionRepository repository, ISubscriptionEntitlementService entitlements)
{
    /// <returns>How many staff members and resources stopped being bookable to fit the new limits.</returns>
    public async Task<IReadOnlyDictionary<string, int>> ChangePlanAsync(SubscriptionChange change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        await repository.ChangePlanAsync(change, cancellationToken).ConfigureAwait(false);
        return await ApplyLimitsAsync(change.TenantId, change.ActorUserId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, int>> SaveOverrideAsync(EntitlementOverride value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        await repository.SaveOverrideAsync(value, cancellationToken).ConfigureAwait(false);
        return await ApplyLimitsAsync(value.TenantId, value.ActorUserId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, int>> DeleteOverrideAsync(int tenantId, string featureKey, long? actorUserId, CancellationToken cancellationToken = default)
    {
        await repository.DeleteOverrideAsync(tenantId, featureKey, actorUserId, cancellationToken).ConfigureAwait(false);
        return await ApplyLimitsAsync(tenantId, actorUserId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Keeps the business within its staff and resource limits (also needed when a grace period runs out, which
    /// changes the plan without a write). Safe to run at any time: within the limits it changes nothing.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> ApplyLimitsAsync(int tenantId, long? actorUserId, CancellationToken cancellationToken = default)
    {
        entitlements.Evict(tenantId);
        var changed = await repository.RemediateAsync(tenantId, actorUserId, cancellationToken).ConfigureAwait(false);
        entitlements.Evict(tenantId);
        return changed;
    }

    public Task<IReadOnlyList<PricingPlan>> ListPublicPlansAsync(CancellationToken cancellationToken = default) =>
        repository.ListPublicPlansAsync(cancellationToken);
}
