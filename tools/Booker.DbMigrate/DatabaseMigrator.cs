using System.Data;
using Microsoft.Data.SqlClient;

namespace Booker.DbMigrate;

public sealed record MigrationResult(IReadOnlyList<string> Applied, IReadOnlyList<string> Pending, bool DryRun);

/// <summary>
/// Applies the SQL command files in /database to a database and journals them in KB_SchemaVersions.
/// The runner's own SQL lives in /database/runner; this class only reads and executes files.
/// </summary>
public sealed class DatabaseMigrator(string databaseFolder, TextWriter log)
{
    private string RunnerScript(string name) => Path.Combine(databaseFolder, "runner", name);

    /// <summary>Creates the database named in the connection string if it does not exist (connects to master).</summary>
    public async Task CreateDatabaseIfMissingAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("The connection string must name a database (Database=...).", nameof(connectionString));
        }

        builder.InitialCatalog = "master";
        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var script = SqlScript.Load(databaseFolder, RunnerScript("create-database.sql"));
        await ExecuteAsync(connection, null, script, new Dictionary<string, string> { ["DatabaseName"] = database }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<MigrationResult> MigrateAsync(string connectionString, bool dryRun = false, CancellationToken cancellationToken = default)
    {
        var catalog = ScriptCatalog.Load(databaseFolder);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(connection, null, SqlScript.Load(databaseFolder, RunnerScript("journal-ensure.sql")), null, cancellationToken).ConfigureAwait(false);
        var journal = await ReadJournalAsync(connection, cancellationToken).ConfigureAwait(false);

        CheckMigrationHistory(catalog, journal);

        var pending = catalog.Where(e => IsPending(e, journal)).ToList();
        if (dryRun)
        {
            foreach (var entry in pending)
            {
                await log.WriteLineAsync($"pending  {entry.Script.Name}").ConfigureAwait(false);
            }

            return new MigrationResult([], pending.Select(e => e.Script.Name).ToList(), DryRun: true);
        }

        var applied = new List<string>();
        foreach (var entry in pending)
        {
            await ApplyAsync(connection, entry, cancellationToken).ConfigureAwait(false);
            applied.Add(entry.Script.Name);
            await log.WriteLineAsync($"applied  {entry.Script.Name}").ConfigureAwait(false);
        }

        var changes = pending.Count(e => e.Kind != ScriptKind.Always);
        await log.WriteLineAsync(changes == 0 ? "Database is up to date (permissions refreshed)." : $"{changes} script(s) applied, permissions refreshed.").ConfigureAwait(false);
        return new MigrationResult(applied, [], DryRun: false);
    }

    /// <summary>Runs one SQL command file outside the journal (for example tools/create-app-login.sql).</summary>
    public static async Task RunFileAsync(string connectionString, string path, IReadOnlyDictionary<string, string>? variables = null, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var script = SqlScript.FromText(Path.GetFileName(path), await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
        await ExecuteAsync(connection, null, script, variables, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsPending(CatalogEntry entry, Dictionary<string, byte[]> journal) => entry.Kind switch
    {
        ScriptKind.Always => true,
        _ => !journal.TryGetValue(entry.Script.Name, out var checksum) || !checksum.AsSpan().SequenceEqual(entry.Script.Checksum),
    };

    private static void CheckMigrationHistory(IReadOnlyList<CatalogEntry> catalog, Dictionary<string, byte[]> journal)
    {
        var migrations = catalog.Where(e => e.Kind == ScriptKind.Migration).ToList();
        foreach (var migration in migrations)
        {
            if (journal.TryGetValue(migration.Script.Name, out var checksum) && !checksum.AsSpan().SequenceEqual(migration.Script.Checksum))
            {
                throw new MigrationException(
                    $"{migration.Script.Name} has changed since it was applied. Migrations must not be edited after they run: add a new migration instead.");
            }
        }

        var files = migrations.Select(m => m.Script.Name).ToHashSet(StringComparer.Ordinal);
        var missing = journal.Keys.Where(k => k.StartsWith("migrations/", StringComparison.Ordinal) && !files.Contains(k)).ToList();
        if (missing.Count > 0)
        {
            throw new MigrationException("Applied migrations are missing from the folder: " + string.Join(", ", missing));
        }

        // A new migration numbered below one already applied would run out of order.
        var lastApplied = migrations.Where(m => journal.ContainsKey(m.Script.Name)).Select(m => m.Script.Name).DefaultIfEmpty(string.Empty).Max(StringComparer.Ordinal)!;
        var outOfOrder = migrations.Where(m => !journal.ContainsKey(m.Script.Name) && string.CompareOrdinal(m.Script.Name, lastApplied) < 0).Select(m => m.Script.Name).ToList();
        if (outOfOrder.Count > 0)
        {
            throw new MigrationException($"Migrations {string.Join(", ", outOfOrder)} are numbered before {lastApplied}, which has already run. Renumber them.");
        }
    }

    private async Task ApplyAsync(SqlConnection connection, CatalogEntry entry, CancellationToken cancellationToken)
    {
        var script = entry.Script;
        SqlTransaction? transaction = null;
        if (script.UsesTransaction)
        {
            transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await ExecuteAsync(connection, transaction, script, null, cancellationToken).ConfigureAwait(false);
            await RecordAsync(connection, transaction, entry, cancellationToken).ConfigureAwait(false);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            if (transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (InvalidOperationException)
                {
                    // SQL Server already rolled back (for example after a severe error).
                }
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task RecordAsync(SqlConnection connection, SqlTransaction? transaction, CatalogEntry entry, CancellationToken cancellationToken)
    {
        var record = SqlScript.Load(databaseFolder, RunnerScript("journal-record.sql"));
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = record.Text;
        command.Parameters.Add(new SqlParameter("@ScriptName", SqlDbType.NVarChar, 260) { Value = entry.Script.Name });
        command.Parameters.Add(new SqlParameter("@ScriptKind", SqlDbType.VarChar, 20) { Value = entry.Kind.ToString() });
        command.Parameters.Add(new SqlParameter("@Checksum", SqlDbType.Binary, 32) { Value = entry.Script.Checksum });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Dictionary<string, byte[]>> ReadJournalAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var list = SqlScript.Load(databaseFolder, RunnerScript("journal-list.sql"));
        await using var command = connection.CreateCommand();
        command.CommandText = list.Text;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var journal = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            journal[reader.GetString(0)] = (byte[])reader[2];
        }

        return journal;
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction? transaction, SqlScript script, IReadOnlyDictionary<string, string>? variables, CancellationToken cancellationToken)
    {
        foreach (var batch in script.Batches(variables))
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = batch.Sql;
            command.CommandTimeout = 0; // index builds and data motion can be slow
            try
            {
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (SqlException ex)
            {
                throw new MigrationException($"{script.Name}, batch starting at line {batch.StartLine}, line {batch.StartLine + ex.LineNumber - 1}: {ex.Message}", ex);
            }
        }
    }
}

public sealed class MigrationException : Exception
{
    public MigrationException()
    {
    }

    public MigrationException(string message)
        : base(message)
    {
    }

    public MigrationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
