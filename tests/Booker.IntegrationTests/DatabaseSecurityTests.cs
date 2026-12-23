using System.Reflection;
using Booker.Infrastructure.Data;
using Microsoft.Data.SqlClient;

namespace Booker.IntegrationTests;

/// <summary>The runtime login can execute KB_SP_ procedures and nothing else (spec §7, ADR-003).</summary>
public sealed partial class DatabaseSecurityTests(SqlServerFixture sql)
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

    // ------------------------------------------------------------------ Phase 15 database permission review

    [Fact]
    public async Task The_application_login_has_only_connect_and_belongs_only_to_the_executor_role()
    {
        await using var connection = new SqlConnection(sql.AppConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        // What the login may do in the database itself: connect, and execute only through its role.
        var permissions = await ListAsync(connection, "SELECT permission_name FROM fn_my_permissions(NULL, 'DATABASE') ORDER BY permission_name");
        // VIEW ANY COLUMN … KEY DEFINITION is SQL Server's default grant to public (metadata only, no data).
        Assert.Equal(["CONNECT"], permissions.Where(p => p != "EXECUTE" && !p.StartsWith("VIEW ANY COLUMN", StringComparison.Ordinal)).ToList());

        var roles = await ListAsync(connection, """
            SELECT r.name FROM sys.database_role_members AS m
              JOIN sys.database_principals AS r ON r.principal_id = m.role_principal_id
             WHERE m.member_principal_id = USER_ID() ORDER BY r.name
            """);
        Assert.Equal(["kb_app_executor"], roles);
        Assert.Equal(0, await ScalarIntAsync(connection, "SELECT IS_SRVROLEMEMBER('sysadmin')"));
        Assert.Equal(0, await ScalarIntAsync(connection, "SELECT IS_MEMBER('db_owner')"));
    }

    [Fact]
    public async Task The_executor_role_holds_only_execute_on_procedures_and_table_types()
    {
        await using var connection = new SqlConnection(sql.AdminConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        connection.ChangeDatabase(sql.DatabaseName);
        var grants = await ListAsync(connection, """
            SELECT CONCAT(p.permission_name COLLATE DATABASE_DEFAULT, ' ', p.class_desc COLLATE DATABASE_DEFAULT, ' ', COALESCE(o.name, t.name, '-') COLLATE DATABASE_DEFAULT)
              FROM sys.database_permissions AS p
              LEFT JOIN sys.objects AS o ON p.class = 1 AND o.object_id = p.major_id
              LEFT JOIN sys.types AS t ON p.class = 6 AND t.user_type_id = p.major_id
             WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID('kb_app_executor') AND p.state IN ('G', 'W')
            """);
        Assert.True(grants.Count > 250, $"Only {grants.Count} grants.");
        var unexpected = grants.Where(g => !ExecuteGrant().IsMatch(g)).ToList();
        Assert.True(unexpected.Count == 0, "Unexpected grants to kb_app_executor: " + string.Join(", ", unexpected));
    }

    [Fact]
    public async Task No_procedure_uses_dynamic_sql_or_runs_as_another_user()
    {
        await using var connection = new SqlConnection(sql.AdminConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        connection.ChangeDatabase(sql.DatabaseName);
        var offenders = await ListAsync(connection, """
            SELECT o.name FROM sys.sql_modules AS m JOIN sys.objects AS o ON o.object_id = m.object_id
             WHERE o.name LIKE 'KB[_]%'
               AND (m.definition LIKE '%sp[_]executesql%' OR m.definition LIKE '%EXEC (@%' OR m.definition LIKE '%EXEC(@%'
                    OR m.definition LIKE '%EXECUTE (@%' OR m.execute_as_principal_id IS NOT NULL)
            """);
        Assert.True(offenders.Count == 0, "Dynamic SQL or EXECUTE AS in: " + string.Join(", ", offenders));
    }

    private static async Task<List<string>> ListAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text; // Test-only catalogue queries.
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private static async Task<int> ScalarIntAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        return Convert.ToInt32(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^EXECUTE (OBJECT_OR_COLUMN KB_SP_\w+|TYPE KB_TT_\w+)$")]
    private static partial System.Text.RegularExpressions.Regex ExecuteGrant();
}
