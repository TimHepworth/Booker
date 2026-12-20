using Booker.Domain.Exceptions;
using Booker.Infrastructure.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Booker.IntegrationTests;

/// <summary>
/// The shared stored-procedure executor against SQL Server, using test-only KB_SP_Test_ procedures
/// (Sql/TestProcedures.sql) so every feature is covered independently of business procedures.
/// </summary>
public sealed class ExecutorTests(SqlServerFixture sql)
{
    private static readonly StoredProcedure Echo = new("dbo.KB_SP_Test_Echo");
    private static readonly StoredProcedure SumIds = new("dbo.KB_SP_Test_SumIds");
    private static readonly StoredProcedure Delay = new("dbo.KB_SP_Test_Delay");
    private static readonly StoredProcedure Raise = new("dbo.KB_SP_Test_Raise");
    private static readonly StoredProcedure RaiseLate = new("dbo.KB_SP_Test_RaiseAfterFirstResult");

    private SqlDatabaseExecutor CreateExecutor(int timeoutSeconds = 30)
    {
        var options = Options.Create(new DatabaseOptions { ConnectionString = sql.AppConnectionString, CommandTimeoutSeconds = timeoutSeconds });
        return new SqlDatabaseExecutor(new SqlSession(options), options, NullLogger<SqlDatabaseExecutor>.Instance);
    }

    [Fact]
    public async Task Typed_parameters_outputs_and_return_values_round_trip()
    {
        var parameters = new ParameterBuilder()
            .Int("@Number", 21)
            .NVarChar("@Text", "Crème brûlée", 50)
            .OutputInt("@Doubled")
            .ReturnValue();

        var row = await CreateExecutor().QuerySingleAsync(Echo, r => (Number: r.GetInt32("Number"), Text: r.GetString("Text")), parameters, TestContext.Current.CancellationToken);

        Assert.Equal((21, "Crème brûlée"), row);
        Assert.Equal(42, parameters.GetOutput<int>("@Doubled"));
        Assert.Equal(7, parameters.GetReturnValue());
    }

    [Fact]
    public async Task Multiple_result_sets_are_read_in_order()
    {
        var parameters = new ParameterBuilder().Int("@Number", 1).NVarChar("@Text", "a", 50).OutputInt("@Doubled");

        var (first, second) = await CreateExecutor().QueryMultipleAsync(Echo, async (reader, ct) =>
        {
            var a = await reader.ReadSingleOrDefaultAsync(r => r.GetInt32("Number"), ct);
            var b = await reader.ReadAsync(r => r.GetString("Marker"), ct);
            return (a, b);
        }, parameters, TestContext.Current.CancellationToken);

        Assert.Equal(1, first);
        Assert.Equal(["second"], second);
    }

    [Fact]
    public async Task Table_valued_parameters_are_sent()
    {
        var parameters = new ParameterBuilder().IdList("@Ids", [3, 4, 5, 5]);

        var result = await CreateExecutor().QuerySingleAsync(SumIds, r => (Count: r.GetInt32("IdCount"), Total: r.GetInt64("Total")), parameters, TestContext.Current.CancellationToken);

        Assert.Equal((3, 12L), result); // duplicates removed by the builder
    }

    [Fact]
    public async Task Empty_table_valued_parameter_is_accepted()
    {
        var result = await CreateExecutor().QuerySingleAsync(SumIds, r => r.GetInt32("IdCount"), new ParameterBuilder().IdList("@Ids", []), TestContext.Current.CancellationToken);
        Assert.Equal(0, result);
    }

    [Theory]
    [InlineData(50400, typeof(DomainValidationException))]
    [InlineData(50403, typeof(TenantAccessDeniedException))]
    [InlineData(50404, typeof(NotFoundException))]
    [InlineData(50409, typeof(ConcurrencyConflictException))]
    [InlineData(50999, typeof(DataAccessException))]
    public async Task Database_errors_are_translated(int number, Type expected)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            CreateExecutor().ExecuteNonQueryAsync(Raise, new ParameterBuilder().Int("@Number", number), TestContext.Current.CancellationToken));
        Assert.IsType(expected, error);
    }

    [Fact]
    public async Task Errors_raised_after_the_first_result_set_are_not_lost()
    {
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            CreateExecutor().QueryAsync(RaiseLate, r => r.GetInt32("Number"), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Command_timeout_is_applied()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() =>
            CreateExecutor(timeoutSeconds: 1).ExecuteNonQueryAsync(Delay, new ParameterBuilder().Int("@Seconds", 5), TestContext.Current.CancellationToken));
        var data = Assert.IsType<DataAccessException>(error);
        Assert.Equal(-2, data.SqlErrorNumber); // SQL client timeout
    }

    [Fact]
    public async Task Cancellation_stops_a_running_procedure()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(300));
        var started = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateExecutor().ExecuteNonQueryAsync(Delay, new ParameterBuilder().Int("@Seconds", 10), cts.Token));

        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5), $"Cancellation took {started.Elapsed}.");
    }
}
