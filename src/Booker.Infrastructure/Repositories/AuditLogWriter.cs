using Booker.Application.Auditing;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class AuditLogWriter(IDatabaseExecutor db) : IAuditLogWriter
{
    public Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return db.ExecuteNonQueryAsync(
            KbProcedures.AuditLog.Write,
            new ParameterBuilder()
                .Int("@TenantId", entry.TenantId)
                .BigInt("@ActorUserId", entry.ActorUserId)
                .VarChar("@ActorKind", entry.ActorKind, 20)
                .VarChar("@Action", entry.Action, 100)
                .VarChar("@EntityType", entry.EntityType, 100)
                .VarChar("@EntityId", entry.EntityId, 64)
                .NVarChar("@DetailsJson", entry.DetailsJson, -1),
            cancellationToken);
    }
}
