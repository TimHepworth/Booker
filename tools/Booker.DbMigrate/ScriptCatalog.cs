using System.Text.RegularExpressions;

namespace Booker.DbMigrate;

public enum ScriptKind
{
    /// <summary>Schema or data change. Runs once, in number order. Must not be edited after it has run.</summary>
    Migration,

    /// <summary>CREATE OR ALTER objects and idempotent seed data. Re-run whenever the file changes.</summary>
    Repeatable,

    /// <summary>Runs on every update (permission grants).</summary>
    Always,
}

public sealed record CatalogEntry(SqlScript Script, ScriptKind Kind);

/// <summary>
/// The SQL command files under /database, in the order they are applied:
/// migrations (numbered), functions, stored procedures, seed data, then security.
/// </summary>
public static partial class ScriptCatalog
{
    private static readonly (string Folder, ScriptKind Kind)[] Folders =
    [
        ("migrations", ScriptKind.Migration),
        ("functions", ScriptKind.Repeatable),
        ("stored-procedures", ScriptKind.Repeatable),
        ("seed", ScriptKind.Repeatable),
        ("security", ScriptKind.Always),
    ];

    public static IReadOnlyList<CatalogEntry> Load(string databaseFolder)
    {
        if (!Directory.Exists(Path.Combine(databaseFolder, "migrations")))
        {
            throw new DirectoryNotFoundException($"'{databaseFolder}' is not the Booker database folder (no migrations folder).");
        }

        var entries = new List<CatalogEntry>();
        foreach (var (folder, kind) in Folders)
        {
            var path = Path.Combine(databaseFolder, folder);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.sql").Order(StringComparer.Ordinal))
            {
                if (kind == ScriptKind.Migration && !MigrationName().IsMatch(Path.GetFileName(file)))
                {
                    throw new InvalidOperationException($"Migration '{Path.GetFileName(file)}' must be named NNNN_Description.sql.");
                }

                entries.Add(new CatalogEntry(SqlScript.Load(databaseFolder, file), kind));
            }
        }

        var duplicates = entries.Where(e => e.Kind == ScriptKind.Migration)
            .GroupBy(e => Path.GetFileName(e.Script.Name)[..4], StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        if (duplicates.Count > 0)
        {
            throw new InvalidOperationException("Two migrations share the number " + string.Join(", ", duplicates) + ".");
        }

        return entries;
    }

    /// <summary>Finds /database by walking up from <paramref name="start"/>.</summary>
    public static string FindDatabaseFolder(string start)
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "database", "migrations");
            if (Directory.Exists(candidate))
            {
                return Path.GetDirectoryName(candidate)!;
            }
        }

        throw new DirectoryNotFoundException($"No database/migrations folder found above '{start}'. Use --database-folder.");
    }

    [GeneratedRegex(@"^\d{4}_[A-Za-z0-9_]+\.sql$")]
    private static partial Regex MigrationName();
}
