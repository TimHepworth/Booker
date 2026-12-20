using System.Data.Common;

namespace Booker.Infrastructure.Data;

/// <summary>
/// The single shared component that executes Booker stored procedures (spec §7). Every call uses
/// CommandType.StoredProcedure. Commands enlist in the active <see cref="Application.Abstractions.IUnitOfWork"/>
/// when one exists.
/// </summary>
public interface IDatabaseExecutor
{
    Task<int> ExecuteNonQueryAsync(StoredProcedure procedure, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default);

    Task<T?> ExecuteScalarAsync<T>(StoredProcedure procedure, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<T>> QueryAsync<T>(StoredProcedure procedure, Func<DbRecord, T> map, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default);

    /// <summary>Returns the only row, or default when there is none. Throws when there is more than one.</summary>
    Task<T?> QuerySingleAsync<T>(StoredProcedure procedure, Func<DbRecord, T> map, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default);

    Task<TResult> QueryMultipleAsync<TResult>(StoredProcedure procedure, Func<MultiResultReader, CancellationToken, Task<TResult>> read, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default);

    Task ExecuteReaderAsync(StoredProcedure procedure, Func<DbDataReader, CancellationToken, Task> read, ParameterBuilder? parameters = null, CancellationToken cancellationToken = default);
}
