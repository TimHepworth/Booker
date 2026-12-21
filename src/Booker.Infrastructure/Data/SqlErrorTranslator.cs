using System.Text.RegularExpressions;
using Booker.Domain.Exceptions;
using Microsoft.Data.SqlClient;

namespace Booker.Infrastructure.Data;

/// <summary>
/// Maps SQL Server errors to Booker exceptions (DATABASE.md §6). Business errors raised by
/// procedures (50000–59999) carry a reason code as their message. Unknown errors become
/// <see cref="DataAccessException"/> with the original as InnerException, so nothing is swallowed
/// and raw SQL messages never reach users.
/// </summary>
public static partial class SqlErrorTranslator
{
    public static Exception Translate(SqlException exception, StoredProcedure procedure)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Translate(exception.Number, exception.Message, exception, procedure);
    }

    internal static Exception Translate(int number, string message, Exception original, StoredProcedure procedure) => number switch
    {
        50400 => new DomainValidationException(ReasonCode(message), original),
        50403 => new TenantAccessDeniedException(original),
        50404 => new NotFoundException(original),
        50409 => new ConcurrencyConflictException(original),
        50410 => new ImmutableRecordException(original),
        2601 or 2627 => new DuplicateKeyException(ConstraintName(message), original),
        _ => new DataAccessException(procedure.Name, number, original),
    };

    private static string ReasonCode(string message)
    {
        var trimmed = message.Trim();
        return ReasonCodePattern().IsMatch(trimmed) ? trimmed : "ValidationFailed";
    }

    private static string ConstraintName(string message)
    {
        var match = ConstraintPattern().Match(message);
        if (match.Success)
        {
            return match.Groups["name"].Value;
        }

        var index = IndexPattern().Match(message);
        return index.Success ? index.Groups["name"].Value : "Unknown";
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9.]{1,99}$")]
    private static partial Regex ReasonCodePattern();

    [GeneratedRegex(@"constraint '(?<name>[^']+)'")]
    private static partial Regex ConstraintPattern();

    [GeneratedRegex(@"unique index '(?<name>[^']+)'")]
    private static partial Regex IndexPattern();
}

/// <summary>An unexpected database failure. The message is safe to log; never show it to users.</summary>
public sealed class DataAccessException(string procedure, int sqlErrorNumber, Exception inner)
    : Exception($"Stored procedure {procedure} failed with SQL error {sqlErrorNumber}.", inner)
{
    public string Procedure { get; } = procedure;

    public int SqlErrorNumber { get; } = sqlErrorNumber;
}
