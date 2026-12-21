using Booker.Application.Payments;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class PaymentReconciliationRepository(IDatabaseExecutor db) : IPaymentReconciliationRepository
{
    public Task<IReadOnlyList<ReconciliationIssue>> CheckAsync(int? tenantId, DateTime nowUtc, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.PaymentReconciliation.Check,
            r => new ReconciliationIssue(r.GetString("RuleCode"), r.GetNullableInt32("TenantId"), r.GetString("EntityType"), r.GetString("EntityId"), r.GetNullableString("Detail")),
            new ParameterBuilder().Int("@TenantId", tenantId).DateTime2("@NowUtc", nowUtc, 0), cancellationToken);
}
