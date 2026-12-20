using System.Data;
using Booker.Application.Abstractions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Booker.Infrastructure.Data;

/// <summary>
/// Scoped connection and transaction holder. Implements <see cref="IUnitOfWork"/>. Outside a unit
/// of work each command uses its own pooled connection.
/// </summary>
public sealed class SqlSession(IOptions<DatabaseOptions> options) : IUnitOfWork, IAsyncDisposable, IDisposable
{
    private SqlConnection? _connection;
    private SqlTransaction? _transaction;

    public bool IsActive => _transaction is not null;

    internal SqlConnection? Connection => _connection;

    internal SqlTransaction? Transaction => _transaction;

    internal SqlConnection CreateConnection() => new(options.Value.ConnectionString);

    public async Task BeginAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            throw new InvalidOperationException("A unit of work is already active in this scope.");
        }

        _connection ??= CreateConnection();
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        _transaction = (SqlTransaction)await _connection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
    }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        var transaction = _transaction ?? throw new InvalidOperationException("No unit of work is active.");
        try
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await EndAsync().ConfigureAwait(false);
        }
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is null)
        {
            return;
        }

        try
        {
            // XACT_ABORT in procedures may already have rolled back; ignore "no transaction" states.
            if (_transaction.Connection is not null)
            {
                await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException)
        {
            // The server already rolled the transaction back (a procedure raised an error under
            // XACT_ABORT). Nothing remains to roll back.
        }
        finally
        {
            await EndAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await RollbackAsync().ConfigureAwait(false);
        }

        await EndAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        // Synchronous disposal for scopes disposed synchronously; an open transaction is rolled back by disposal.
        _transaction?.Dispose();
        _transaction = null;
        _connection?.Dispose();
        _connection = null;
    }

    private async Task EndAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
            _transaction = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }
    }
}
