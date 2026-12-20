using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booker.Infrastructure.Data;

/// <inheritdoc />
public sealed partial class SqlDatabaseExecutor(SqlSession session, IOptions<DatabaseOptions> options, ILogger<SqlDatabaseExecutor> logger)
    : IDatabaseExecutor
{
    public Task<int> ExecuteNonQueryAsync(StoredProcedure procedure, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default) =>
        RunAsync(procedure, parameters, (command, ct) => command.ExecuteNonQueryAsync(ct), cancellationToken);

    public Task<T?> ExecuteScalarAsync<T>(StoredProcedure procedure, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default) =>
        RunAsync(procedure, parameters, async (command, ct) =>
        {
            var value = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return value is null or DBNull ? default : (T)value;
        }, cancellationToken);

    public Task<IReadOnlyList<T>> QueryAsync<T>(StoredProcedure procedure, Func<DbRecord, T> map, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(map);
        return RunAsync(procedure, parameters, async (command, ct) =>
        {
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var rows = await ReadAllAsync(reader, map, ct).ConfigureAwait(false);
            await DrainAsync(reader, ct).ConfigureAwait(false);
            return rows;
        }, cancellationToken);
    }

    public async Task<T?> QuerySingleAsync<T>(StoredProcedure procedure, Func<DbRecord, T> map, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default)
    {
        var rows = await QueryAsync(procedure, map, parameters, cancellationToken).ConfigureAwait(false);
        return rows.Count switch
        {
            0 => default,
            1 => rows[0],
            _ => throw new InvalidOperationException($"{procedure} returned {rows.Count} rows where at most one was expected."),
        };
    }

    public Task<TResult> QueryMultipleAsync<TResult>(StoredProcedure procedure, Func<MultiResultReader, CancellationToken, Task<TResult>> read, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        return RunAsync(procedure, parameters, async (command, ct) =>
        {
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var result = await read(new MultiResultReader(reader), ct).ConfigureAwait(false);
            await DrainAsync(reader, ct).ConfigureAwait(false);
            return result;
        }, cancellationToken);
    }

    public Task ExecuteReaderAsync(StoredProcedure procedure, Func<DbDataReader, CancellationToken, Task> read, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        return RunAsync(procedure, parameters, async (command, ct) =>
        {
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await read(reader, ct).ConfigureAwait(false);
            await DrainAsync(reader, ct).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    internal static async Task<IReadOnlyList<T>> ReadAllAsync<T>(DbDataReader reader, Func<DbRecord, T> map, CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        DbRecord? record = null;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            record ??= new DbRecord(reader);
            rows.Add(map(record));
        }

        return rows;
    }

    /// <summary>Reads remaining result sets so errors raised after the first result set surface as exceptions.</summary>
    private static async Task DrainAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
            }
        }
    }

    private async Task<T> RunAsync<T>(StoredProcedure procedure, ParameterBuilder? parameters, Func<SqlCommand, CancellationToken, Task<T>> execute, CancellationToken cancellationToken)
    {
        if (procedure.Name is null)
        {
            throw new ArgumentException("A stored procedure must be specified.", nameof(procedure));
        }

        var ownsConnection = !session.IsActive;
        var connection = ownsConnection ? session.CreateConnection() : session.Connection!;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (ownsConnection)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var command = connection.CreateCommand();
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = procedure.Name;
            command.CommandTimeout = options.Value.CommandTimeoutSeconds;
            command.Transaction = session.Transaction;
            if (parameters is not null)
            {
                foreach (var parameter in parameters.Parameters)
                {
                    command.Parameters.Add(parameter);
                }
            }

            try
            {
                var result = await execute(command, cancellationToken).ConfigureAwait(false);
                LogExecuted(logger, procedure.Name, stopwatch.ElapsedMilliseconds);
                return result;
            }
            finally
            {
                // Parameters stay readable by the caller (outputs) but are detached so the builder can be reused.
                command.Parameters.Clear();
            }
        }
        catch (SqlException ex) when (cancellationToken.IsCancellationRequested)
        {
            // SqlClient reports a cancelled command as a SqlException; callers expect cancellation.
            throw new OperationCanceledException($"{procedure} was cancelled.", ex, cancellationToken);
        }
        catch (SqlException ex)
        {
            var translated = SqlErrorTranslator.Translate(ex, procedure);
            if (translated is DataAccessException)
            {
                LogFailed(logger, ex, procedure.Name, ex.Number);
            }

            throw translated;
        }
        finally
        {
            if (ownsConnection)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Executed {Procedure} in {ElapsedMs} ms")]
    private static partial void LogExecuted(ILogger logger, string procedure, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Stored procedure {Procedure} failed with SQL error {Number}")]
    private static partial void LogFailed(ILogger logger, Exception exception, string procedure, int number);
}
