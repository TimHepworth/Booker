using System.Data;

namespace Booker.Application.Abstractions;

/// <summary>
/// Groups several stored procedure calls into one SQL Server transaction (ARCHITECTURE §5.2).
/// Scoped per request or job.
/// </summary>
public interface IUnitOfWork
{
    bool IsActive { get; }

    Task BeginAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
