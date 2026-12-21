using Booker.DbMigrate;
using Booker.Tests.Shared;
using Microsoft.Data.SqlClient;

namespace Booker.IntegrationTests;

/// <summary>The SQL script migrator (ADR-005) against real databases, using a copy of /database.</summary>
public sealed class MigratorTests(SqlServerFixture sql) : IDisposable
{
    private readonly string _folder = CopyDatabaseFolder();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Second_run_changes_nothing_but_refreshes_permissions()
    {
        var (migrator, connection) = await NewDatabaseAsync();

        var second = await migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["security/Grants.sql"], second.Applied);
    }

    [Fact]
    public async Task Verify_passes_on_an_up_to_date_database_and_fails_when_a_script_is_not_applied()
    {
        // Phase 15 deployment verification: --verify changes nothing and exits 4 when the database is behind the folder.
        var (_, connection) = await NewDatabaseAsync();
        Assert.Equal(0, await Booker.DbMigrate.Program.Main(["--connection", connection, "--database-folder", _folder, "--verify"]));

        await File.AppendAllTextAsync(Path.Combine(_folder, "stored-procedures", "KB_SP_Tenant_Get.sql"), "\n-- changed\n", TestContext.Current.CancellationToken);
        Assert.Equal(4, await Booker.DbMigrate.Program.Main(["--connection", connection, "--database-folder", _folder, "--verify"]));
        Assert.Equal(4, await Booker.DbMigrate.Program.Main(["--connection", connection, "--database-folder", _folder, "--verify"]));
    }

    [Fact]
    public async Task Dry_run_lists_pending_scripts_without_applying_them()
    {
        var connection = sql.NewScratchDatabase();
        var migrator = new DatabaseMigrator(_folder, TextWriter.Null);
        await migrator.CreateDatabaseIfMissingAsync(connection, TestContext.Current.CancellationToken);

        var dry = await migrator.MigrateAsync(connection, dryRun: true, TestContext.Current.CancellationToken);

        Assert.Contains("migrations/0002_Foundation_Schema.sql", dry.Pending);
        Assert.Null(await ScalarAsync(connection, "SELECT OBJECT_ID(N'dbo.KB_Users')"));
    }

    [Fact]
    public async Task Changed_procedure_is_re_applied()
    {
        var (migrator, connection) = await NewDatabaseAsync();
        await File.AppendAllTextAsync(Path.Combine(_folder, "stored-procedures", "KB_SP_Tenant_Get.sql"), "\n-- changed\n", TestContext.Current.CancellationToken);

        var result = await migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("stored-procedures/KB_SP_Tenant_Get.sql", result.Applied);
    }

    [Fact]
    public async Task Editing_an_applied_migration_is_refused()
    {
        var (migrator, connection) = await NewDatabaseAsync();
        await File.AppendAllTextAsync(Path.Combine(_folder, "migrations", "0002_Foundation_Schema.sql"), "\n-- edited\n", TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<MigrationException>(() => migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("0002_Foundation_Schema.sql has changed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_migration_is_rolled_back_and_not_journalled()
    {
        var (migrator, connection) = await NewDatabaseAsync();
        await File.WriteAllTextAsync(Path.Combine(_folder, "migrations", "9999_Broken.sql"), """
            CREATE TABLE dbo.KB_Half (Id INT NOT NULL);
            GO
            SELECT 1 / 0;
            GO
            """, TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<MigrationException>(() => migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("9999_Broken.sql", error.Message, StringComparison.Ordinal);
        Assert.Null(await ScalarAsync(connection, "SELECT OBJECT_ID(N'dbo.KB_Half')"));
        Assert.Equal(0, await ScalarAsync(connection, "SELECT COUNT(*) FROM dbo.KB_SchemaVersions WHERE ScriptName LIKE N'%9999%'"));
    }

    [Fact]
    public async Task New_migration_numbered_before_an_applied_one_is_refused()
    {
        var (migrator, connection) = await NewDatabaseAsync();
        await File.WriteAllTextAsync(Path.Combine(_folder, "migrations", "0001_Late.sql"), "SELECT 1;", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken)); // duplicate number
        File.Move(Path.Combine(_folder, "migrations", "0001_Late.sql"), Path.Combine(_folder, "migrations", "0000_Late.sql"));
        var error = await Assert.ThrowsAsync<MigrationException>(() => migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("Renumber", error.Message, StringComparison.Ordinal);
    }

    private async Task<(DatabaseMigrator Migrator, string Connection)> NewDatabaseAsync()
    {
        var connection = sql.NewScratchDatabase();
        var migrator = new DatabaseMigrator(_folder, TextWriter.Null);
        await migrator.CreateDatabaseIfMissingAsync(connection, TestContext.Current.CancellationToken);
        await migrator.MigrateAsync(connection, cancellationToken: TestContext.Current.CancellationToken);
        return (migrator, connection);
    }

    private static async Task<object?> ScalarAsync(string connectionString, string query)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        var value = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        return value is DBNull ? null : value;
    }

    private static string CopyDatabaseFolder()
    {
        var source = Path.Combine(RepositoryRoot.Find(), "database");
        var target = Path.Combine(Path.GetTempPath(), "booker-db-" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var file in Directory.EnumerateFiles(source, "*.sql", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        return target;
    }
}
