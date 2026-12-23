namespace Booker.Application.Payments;

/// <summary>One thing that does not reconcile (KB_SP_PaymentReconciliation_Check). Ids only, never personal data.</summary>
public sealed record ReconciliationIssue(string RuleCode, int? TenantId, string EntityType, string EntityId, string? Detail);

public interface IPaymentReconciliationRepository
{
    Task<IReadOnlyList<ReconciliationIssue>> CheckAsync(int? tenantId, DateTime nowUtc, CancellationToken cancellationToken = default);
}

/// <summary>
/// Stripe reconciliation (spec Phase 15): checks that each payment recorded from Stripe had its effect exactly once
/// (appointment payments, refunds, SMS credits, invoices) and that nothing is stuck. Run every few hours by the
/// reconciliation worker, on the admin reconciliation page and in tests.
/// </summary>
public sealed class PaymentReconciliationService(IPaymentReconciliationRepository repository, TimeProvider clock)
{
    public Task<IReadOnlyList<ReconciliationIssue>> CheckAsync(int? tenantId = null, CancellationToken cancellationToken = default) =>
        repository.CheckAsync(tenantId, clock.GetUtcNow().UtcDateTime, cancellationToken);
}
