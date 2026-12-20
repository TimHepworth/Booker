using System.Reflection;
using System.Text.RegularExpressions;
using Booker.Infrastructure.Data;

namespace Booker.ArchitectureTests;

/// <summary>Database naming and safety rules (CLAUDE.md, DATABASE.md), checked against the SQL project files.</summary>
public sealed partial class DatabaseConventionTests
{
    private static readonly string Database = Path.Combine(Source.Root, "database");

    public static TheoryData<string, string, string> RepeatableFolders => new()
    {
        { "stored-procedures", "PROCEDURE", "KB_SP_" },
        { "functions", "FUNCTION", "KB_FN_" },
    };

    [Theory]
    [MemberData(nameof(RepeatableFolders))]
    public void Repeatable_objects_use_CREATE_OR_ALTER_with_the_KB_prefix_and_their_file_name(string folder, string objectType, string prefix)
    {
        var path = Path.Combine(Database, folder);
        if (!Directory.Exists(path))
        {
            return; // no functions yet
        }

        foreach (var file in Directory.EnumerateFiles(path, "*.sql"))
        {
            var match = Regex.Match(File.ReadAllText(file), $@"\bCREATE\s+OR\s+ALTER\s+{objectType}\s+dbo\.(?<name>\w+)", RegexOptions.IgnoreCase);
            Assert.True(match.Success, $"{Source.Relative(file)} must use CREATE OR ALTER {objectType} dbo.<name> so it can be re-applied.");
            var name = match.Groups["name"].Value;
            Assert.StartsWith(prefix, name, StringComparison.Ordinal);
            Assert.Equal(Path.GetFileNameWithoutExtension(file), name);
        }
    }

    [Fact]
    public void Migrations_are_numbered_and_create_only_KB_objects()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Database, "migrations"), "*.sql").ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            Assert.Matches(@"^\d{4}_[A-Za-z0-9_]+\.sql$", Path.GetFileName(file));
            var sql = StripComments(File.ReadAllText(file));
            foreach (Match created in Regex.Matches(sql, @"\bCREATE\s+(?<kind>TABLE|TYPE|VIEW)\s+dbo\.(?<name>\w+)", RegexOptions.IgnoreCase))
            {
                var prefix = string.Equals(created.Groups["kind"].Value, "TYPE", StringComparison.OrdinalIgnoreCase) ? "KB_TT_" : "KB_";
                Assert.True(created.Groups["name"].Value.StartsWith(prefix, StringComparison.Ordinal), $"{Source.Relative(file)}: {created.Value}");
            }

            Assert.False(Regex.IsMatch(sql, @"\bCREATE\s+(OR\s+ALTER\s+)?(PROCEDURE|PROC|FUNCTION)\b", RegexOptions.IgnoreCase),
                $"{Source.Relative(file)}: procedures and functions belong in their own re-runnable files, not in migrations.");
        }
    }

    [Fact]
    public void Every_procedure_name_follows_KB_SP_Entity_Action()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Database, "stored-procedures"), "*.sql"))
        {
            Assert.Matches(@"^KB_SP_[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*$", Path.GetFileNameWithoutExtension(file));
        }
    }

    [Fact]
    public void Catalogue_and_database_project_agree()
    {
        var catalogued = typeof(KbProcedures).GetNestedTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.FieldType == typeof(StoredProcedure))
            .Select(f => ((StoredProcedure)f.GetValue(null)!).Name["dbo.".Length..])
            .ToHashSet(StringComparer.Ordinal);
        var files = Directory.EnumerateFiles(Path.Combine(Database, "stored-procedures"), "*.sql")
            .Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Empty(catalogued.Except(files!));
        Assert.Empty(files.Except(catalogued)!);
    }

    [Fact]
    public void Procedures_do_not_build_dynamic_SQL()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(Database, "stored-procedures"), "*.sql")
            .Where(f => DynamicSql().IsMatch(StripComments(File.ReadAllText(f))))
            .Select(Source.Relative)
            .ToList();
        Assert.True(offenders.Count == 0, "Dynamic SQL in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Procedures_set_nocount_and_use_schema_qualified_names()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Database, "stored-procedures"), "*.sql"))
        {
            var sql = StripComments(File.ReadAllText(file));
            Assert.True(sql.Contains("SET NOCOUNT ON", StringComparison.OrdinalIgnoreCase), $"{Source.Relative(file)} lacks SET NOCOUNT ON.");
            var unqualified = UnqualifiedTable().Match(sql);
            Assert.False(unqualified.Success, $"{Source.Relative(file)} uses an unqualified table: '{unqualified.Value}'.");
        }
    }

    [Fact]
    public void Tables_are_only_reached_through_procedures()
    {
        // The application role may execute procedures only; it gets no table grants anywhere in the project.
        var offenders = Source.Files("database", "*.sql")
            .Where(f => Regex.IsMatch(StripComments(File.ReadAllText(f)), @"\bGRANT\s+(SELECT|INSERT|UPDATE|DELETE|ALTER|CONTROL)\b", RegexOptions.IgnoreCase))
            .Select(Source.Relative)
            .ToList();
        Assert.True(offenders.Count == 0, string.Join(", ", offenders));
    }

    private static string StripComments(string sql) => Regex.Replace(Regex.Replace(sql, @"/\*.*?\*/", " ", RegexOptions.Singleline), @"--[^\n]*", " ");

    [GeneratedRegex(@"\bsp_executesql\b|\bEXEC(UTE)?\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex DynamicSql();

    [GeneratedRegex(@"\b(FROM|JOIN|INTO|UPDATE)\s+(?!dbo\.|@|#|\()KB_\w+", RegexOptions.IgnoreCase)]
    private static partial Regex UnqualifiedTable();
}
