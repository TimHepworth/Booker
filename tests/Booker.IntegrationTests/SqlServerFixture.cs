using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Booker.Tests.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Dac;
using Testcontainers.MsSql;

namespace Booker.IntegrationTests;

/// <summary>
/// Gives the test run its own Booker database, deployed from the dacpac exactly as production is, and a
/// least-privilege application login created with tools/create-app-login.sql.
/// SQL Server comes from BOOKER_TEST_SQL_ADMIN (an administrator connection string) when it is set,
/// otherwise from a disposable Testcontainers SQL Server (Docker required).
/// The administrator SQL in this class is test set-up only; application code never runs inline SQL.
/// </summary>
public sealed partial class SqlServerFixture : IAsyncLifetime
{
    private const string AdminVariable = "BOOKER_TEST_SQL_ADMIN";
    private static readonly string[] BuildConfigurations = ["Debug", "Release"];
    private MsSqlContainer? _container;
    private BookerWebFactory? _web;

    public string AdminConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection string for the runtime login (kb_app_executor only).</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    public string DatabaseName { get; } = "BookerTest_" + Guid.NewGuid().ToString("N")[..10];

    private string AppLogin { get; } = "kb_test_" + Guid.NewGuid().ToString("N")[..10];

    public BookerWebFactory Web => _web ??= new BookerWebFactory(AppConnectionString);

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable(AdminVariable);
        if (string.IsNullOrWhiteSpace(server))
        {
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync().ConfigureAwait(false);
            server = _container.GetConnectionString();
        }

        AdminConnectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = "master", TrustServerCertificate = true }.ConnectionString;

        DeployDacpac();

        var appPassword = "Kb!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "a";
        await RunScriptAsync(
            Path.Combine(RepositoryRoot.Find(), "tools", "create-app-login.sql"),
            new Dictionary<string, string> { ["AppLogin"] = AppLogin, ["AppPassword"] = appPassword }).ConfigureAwait(false);

        await RunScriptAsync(Path.Combine(AppContext.BaseDirectory, "Sql", "TestProcedures.sql"), new Dictionary<string, string>()).ConfigureAwait(false);

        AppConnectionString = new SqlConnectionStringBuilder(AdminConnectionString)
        {
            InitialCatalog = DatabaseName,
            UserID = AppLogin,
            Password = appPassword,
            IntegratedSecurity = false,
        }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (_web is not null)
        {
            await _web.DisposeAsync().ConfigureAwait(false);
        }

        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
            return;
        }

        // Shared server: remove what this run created.
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(AdminConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await ExecuteAdminAsync(connection, $"""
            IF DB_ID(N'{DatabaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{DatabaseName}];
            END
            IF SUSER_ID(N'{AppLogin}') IS NOT NULL DROP LOGIN [{AppLogin}];
            """).ConfigureAwait(false);
    }

    /// <summary>Opens an administrator connection to the test database (for assertions only).</summary>
    public async Task<SqlConnection> OpenAdminAsync()
    {
        var connection = new SqlConnection(new SqlConnectionStringBuilder(AdminConnectionString) { InitialCatalog = DatabaseName }.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        return connection;
    }

    private void DeployDacpac()
    {
        var root = RepositoryRoot.Find();
        var dacpac = BuildConfigurations
            .Select(c => Path.Combine(root, "database", "bin", c, "Booker.Database.dacpac"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("Booker.Database.dacpac not found. Build database/Booker.Database.sqlproj first.");

        using var package = DacPackage.Load(dacpac);
        var services = new DacServices(AdminConnectionString);
        services.Deploy(package, DatabaseName, upgradeExisting: false, new DacDeployOptions { CreateNewDatabase = true, BlockOnPossibleDataLoss = true });
    }

    private async Task RunScriptAsync(string path, IReadOnlyDictionary<string, string> variables)
    {
        var script = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        foreach (var (name, value) in variables)
        {
            script = script.Replace($"$({name})", value, StringComparison.Ordinal);
        }

        await using var connection = await OpenAdminAsync().ConfigureAwait(false);
        foreach (var batch in GoSeparator().Split(script).Where(b => !string.IsNullOrWhiteSpace(b)))
        {
            await ExecuteAdminAsync(connection, batch).ConfigureAwait(false);
        }
    }

    private static async Task ExecuteAdminAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoSeparator();
}
