using System.Data.Common;

namespace Booker.Infrastructure.Data;

/// <summary>Reads multiple result sets from one procedure call, in order.</summary>
public sealed class MultiResultReader
{
    private readonly DbDataReader _reader;
    private bool _firstResultConsumed;

    internal MultiResultReader(DbDataReader reader) => _reader = reader;

    public async Task<IReadOnlyList<T>> ReadAsync<T>(Func<DbRecord, T> map, CancellationToken cancellationToken = default)
    {
        await MoveToNextResultAsync(cancellationToken).ConfigureAwait(false);
        return await SqlDatabaseExecutor.ReadAllAsync(_reader, map, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T?> ReadSingleOrDefaultAsync<T>(Func<DbRecord, T> map, CancellationToken cancellationToken = default)
    {
        var rows = await ReadAsync(map, cancellationToken).ConfigureAwait(false);
        return rows.Count switch
        {
            0 => default,
            1 => rows[0],
            _ => throw new InvalidOperationException("Expected at most one row."),
        };
    }

    private async Task MoveToNextResultAsync(CancellationToken cancellationToken)
    {
        if (!_firstResultConsumed)
        {
            _firstResultConsumed = true;
            return;
        }

        if (!await _reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The procedure returned fewer result sets than expected.");
        }
    }
}
