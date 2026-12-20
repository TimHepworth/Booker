using System.Reflection;
using Booker.Infrastructure.Data;
using Microsoft.Data.SqlClient;

namespace Booker.IntegrationTests;

/// <summary>The runtime login can execute KB_SP_ procedures and nothing else (spec §7, ADR-003).</summary>
public sealed class DatabaseSecurityTests(SqlServerFixture sql)
{
    [Theory]
    [InlineData("SELECT TOP (1) 1 FROM dbo.KB_Users")]
    [InlineData("SELECT TOP (1) 1 FROM dbo.KB_Tenants")]
    [InlineData("DELETE FROM dbo.KB_AuditLogs")]
    [InlineData("UPDATE dbo.KB_TenantUsers SET RoleId = 1")]
    public async Task Application_login_cannot_touch_tables_directly(string statement)
    {
        await using var connection = new SqlConnection(sql.AppConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = statement; // Deliberate inline SQL: proving it is refused.

        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
        Assert.Equal(229, error.Number); // permission denied
    }

    [Fact]
    public async Task Every_catalogued_procedure_exists_and_is_executable_by_the_application_login()
    {
        var catalogued = typeof(KbProcedures).GetNestedTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.FieldType == typeof(StoredProcedure))
            .Select(f => ((StoredProcedure)f.GetValue(null)!).Name)
            .ToList();
        Assert.NotEmpty(catalogued);

        await using var connection = new SqlConnection(sql.AppConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        foreach (var name in catalogued)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT HAS_PERMS_BY_NAME(@name, 'OBJECT', 'EXECUTE')";
            command.Parameters.Add(new SqlParameter("@name", System.Data.SqlDbType.NVarChar, 256) { Value = name });
            var allowed = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
            Assert.True(allowed is int and 1, $"{name} is missing or not executable by the application login.");
        }
    }

    [Fact]
    public async Task Every_procedure_in_the_database_follows_the_naming_rule()
    {
        await using var connection = await sql.OpenAdminAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sys.procedures WHERE is_ms_shipped = 0";
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var count = 0;
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            count++;
            Assert.StartsWith("KB_SP_", reader.GetString(0), StringComparison.Ordinal);
        }

        Assert.True(count > 0);
    }

    [Fact]
    public async Task Seed_data_is_deployed()
    {
        await using var connection = await sql.OpenAdminAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM dbo.KB_Roles),
                   (SELECT COUNT(*) FROM dbo.KB_Permissions),
                   (SELECT COUNT(*) FROM dbo.KB_PlatformRoles WHERE Name = N'PlatformAdministrator'),
                   (SELECT COUNT(*) FROM dbo.KB_SchemaVersions WHERE ScriptName LIKE N'seed/%')
            """;
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Assert.Equal(5, reader.GetInt32(0));
        Assert.Equal(12, reader.GetInt32(1));
        Assert.Equal(1, reader.GetInt32(2));
        var seedScripts = Directory.GetFiles(Path.Combine(Booker.Tests.Shared.RepositoryRoot.Find(), "database", "seed"), "*.sql").Length;
        Assert.Equal(seedScripts, reader.GetInt32(3)); // every seed script journalled
    }
}
