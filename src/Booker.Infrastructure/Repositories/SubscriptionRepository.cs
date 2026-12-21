using Booker.Application.Entitlements;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class SubscriptionRepository(IDatabaseExecutor db) : ISubscriptionRepository
{
    public Task<EntitlementSet> GetEntitlementsAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Entitlement.ListForTenant, async (reader, ct) =>
        {
            var plans = await reader.ReadAsync(r => (
                Code: r.GetString("PlanCode"), Fallback: r.GetBoolean("IsFallback"), Status: r.GetNullableString("StatusCode"),
                PeriodEnd: r.GetNullableUtcDateTime("CurrentPeriodEndUtc"), CancelAtEnd: r.GetNullableBoolean("CancelAtPeriodEnd") ?? false,
                GraceEnds: r.GetNullableUtcDateTime("GraceEndsUtc")), ct).ConfigureAwait(false);
            var features = await reader.ReadAsync(r => new EntitlementValue(
                r.GetString("FeatureKey"), r.GetString("ValueType") == "Limit", r.GetNullableBoolean("BoolValue") ?? false, r.GetNullableInt32("LimitValue"),
                r.GetBoolean("IsOverride")), ct).ConfigureAwait(false);
            var plan = plans.Count == 1 ? plans[0] : throw new InvalidOperationException("No default subscription plan is configured.");
            return new EntitlementSet(tenantId, plan.Code, plan.Fallback, plan.Status, plan.PeriodEnd, plan.CancelAtEnd, plan.GraceEnds,
                features.ToDictionary(f => f.FeatureKey, StringComparer.Ordinal));
        }, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public Task ConsumeAsync(int tenantId, string featureKey, DateOnly periodStartLocalDate, int count = 1, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.SubscriptionUsage.Consume, new ParameterBuilder()
            .Int("@TenantId", tenantId).VarChar("@FeatureKey", featureKey, 50).Date("@PeriodStartLocalDate", periodStartLocalDate).Int("@Count", count),
            cancellationToken);

    public async Task<IReadOnlyDictionary<string, int>> GetUsageAsync(int tenantId, DateOnly periodStartLocalDate, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync(KbProcedures.SubscriptionUsage.GetSummary, r => (Key: r.GetString("FeatureKey"), Used: r.GetInt32("UsedCount")),
            new ParameterBuilder().Int("@TenantId", tenantId).Date("@PeriodStartLocalDate", periodStartLocalDate), cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(r => r.Key, r => r.Used, StringComparer.Ordinal);
    }

    public Task ChangePlanAsync(SubscriptionChange change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        return db.ExecuteNonQueryAsync(KbProcedures.TenantSubscription.ChangePlan, new ParameterBuilder()
            .Int("@TenantId", change.TenantId)
            .VarChar("@PlanCode", change.PlanCode, 30)
            .VarChar("@StatusCode", change.StatusCode, 20)
            .DateTime2("@CurrentPeriodEndUtc", change.CurrentPeriodEndUtc)
            .DateTime2("@GraceEndsUtc", change.GraceEndsUtc)
            .VarChar("@EventType", change.EventType, 40)
            .NVarChar("@Detail", change.Detail, 500)
            .BigInt("@ActorUserId", change.ActorUserId), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, int>> RemediateAsync(int tenantId, long? actorUserId, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync(KbProcedures.SubscriptionLimit.Remediate, r => (Key: r.GetString("FeatureKey"), Changed: r.GetInt32("ChangedCount")),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId), cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(r => r.Key, r => r.Changed, StringComparer.Ordinal);
    }

    public Task SaveOverrideAsync(EntitlementOverride value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return db.ExecuteNonQueryAsync(KbProcedures.TenantEntitlementOverride.Save, new ParameterBuilder()
            .Int("@TenantId", value.TenantId)
            .VarChar("@FeatureKey", value.FeatureKey, 50)
            .Bit("@BoolValue", value.Enabled)
            .Int("@LimitValue", value.Limit)
            .NVarChar("@Reason", value.Reason, 500)
            .DateTime2("@ExpiresUtc", value.ExpiresUtc)
            .BigInt("@ActorUserId", value.ActorUserId), cancellationToken);
    }

    public Task DeleteOverrideAsync(int tenantId, string featureKey, long? actorUserId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.TenantEntitlementOverride.Delete, new ParameterBuilder()
            .Int("@TenantId", tenantId).VarChar("@FeatureKey", featureKey, 50).BigInt("@ActorUserId", actorUserId), cancellationToken);

    public Task<IReadOnlyList<PricingPlan>> ListPublicPlansAsync(CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.SubscriptionPlan.ListPublic, async (reader, ct) =>
        {
            var plans = await reader.ReadAsync(r => (Id: r.GetInt16("PlanId"), Code: r.GetString("Code"), Recommended: r.GetBoolean("IsRecommended")), ct)
                .ConfigureAwait(false);
            var prices = await reader.ReadAsync(r => (PlanId: r.GetInt16("PlanId"), Price: new PricingPrice(
                r.GetString("CurrencyCode"), r.GetString("BillingInterval"), r.GetDecimal("Amount"))), ct).ConfigureAwait(false);
            var features = await reader.ReadAsync(r => (PlanId: r.GetInt16("PlanId"), Feature: new PricingFeature(
                r.GetString("FeatureKey"), r.GetString("ValueType") == "Limit", r.GetNullableBoolean("BoolValue") ?? false, r.GetNullableInt32("LimitValue"))), ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<PricingPlan>)[.. plans.Select(p => new PricingPlan(p.Id, p.Code, p.Recommended,
                [.. prices.Where(x => x.PlanId == p.Id).Select(x => x.Price)], [.. features.Where(x => x.PlanId == p.Id).Select(x => x.Feature)]))];
        }, cancellationToken: cancellationToken);
}
