namespace Booker.Application.Auditing;

public interface IAuditLogWriter
{
    Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>An audit entry. Details must not contain passwords, tokens or unnecessary personal data.</summary>
public sealed record AuditEntry(int? TenantId, long? ActorUserId, string Action, string EntityType, string? EntityId, string? DetailsJson = null, string ActorKind = "User");
