using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Booker.ArchitectureTests;

/// <summary>
/// "No inline SQL in application code" (CLAUDE.md, spec §7, ADR-002), enforced by parsing every C# file under /src and /tools.
/// </summary>
public sealed partial class NoInlineSqlTests
{
    private const string ExecutorFile = "src/Booker.Infrastructure/Data/SqlDatabaseExecutor.cs";

    // The database migrator executes the SQL command files in /database; it holds no SQL itself.
    private const string MigratorFile = "tools/Booker.DbMigrate/DatabaseMigrator.cs";
    private const string CatalogueFile = "src/Booker.Infrastructure/Data/KbProcedures.cs";
    private const string NameValidatorFile = "src/Booker.Infrastructure/Data/StoredProcedure.cs";

    private static readonly Lazy<IReadOnlyList<(string File, SyntaxNode Root)>> Trees = new(() =>
        Source.Files("src", "*.cs").Concat(Source.Files("tools", "*.cs"))
            .Select(f => (Source.Relative(f), CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f).GetRoot()))
            .ToList());

    [Fact]
    public void No_string_in_application_code_contains_SQL()
    {
        var offenders = new List<string>();
        foreach (var (file, root) in Trees.Value)
        {
            foreach (var text in StringContents(root))
            {
                if (SqlPattern().IsMatch(text.Value))
                {
                    offenders.Add($"{file}:{text.Line}: {text.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Inline SQL found:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void Stored_procedure_names_appear_only_in_the_catalogue()
    {
        var offenders = Trees.Value
            .Where(t => t.File is not (CatalogueFile or NameValidatorFile))
            .SelectMany(t => StringContents(t.Root).Where(s => s.Value.Contains("KB_SP_", StringComparison.Ordinal)).Select(s => $"{t.File}:{s.Line}"))
            .ToList();
        Assert.True(offenders.Count == 0, "Procedure names outside KbProcedures: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Only_the_executor_sets_command_text_and_it_never_uses_text_commands()
    {
        var offenders = new List<string>();
        foreach (var (file, root) in Trees.Value)
        {
            foreach (var name in root.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                var id = name.Identifier.ValueText;
                var line = name.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                if (id is "AddWithValue" or "ExecuteSqlRaw" or "FromSqlRaw" or "SqlQuery")
                {
                    offenders.Add($"{file}:{line}: {id}");
                }

                if (id == "CommandText" && file is not (ExecutorFile or MigratorFile))
                {
                    offenders.Add($"{file}:{line}: CommandText outside the executor");
                }

                if (id == "Text" && name.Parent is MemberAccessExpressionSyntax { Expression: var target } && target.ToString().EndsWith("CommandType", StringComparison.Ordinal))
                {
                    offenders.Add($"{file}:{line}: CommandType.Text");
                }

                if (id is "TableDirect" && name.Parent is MemberAccessExpressionSyntax)
                {
                    offenders.Add($"{file}:{line}: CommandType.TableDirect");
                }
            }
        }

        Assert.True(offenders.Count == 0, string.Join('\n', offenders));

        var executor = File.ReadAllText(Path.Combine(Source.Root, ExecutorFile));
        Assert.Contains("CommandType.StoredProcedure", executor, StringComparison.Ordinal);
    }

    [Fact]
    public void Razor_views_contain_no_SQL()
    {
        var offenders = Source.Files("src", "*.cshtml")
            .Where(f => SqlPattern().IsMatch(File.ReadAllText(f)))
            .Select(Source.Relative)
            .ToList();
        Assert.True(offenders.Count == 0, string.Join(", ", offenders));
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.KB_Users", true)]
    [InlineData("insert into KB_Tenants values (1)", true)]
    [InlineData("UPDATE dbo.KB_Tenants SET DisplayName = 'x'", true)]
    [InlineData("delete from KB_AuditLogs", true)]
    [InlineData("EXEC dbo.KB_SP_User_Create", true)]
    [InlineData("exec sp_executesql @sql", true)]
    [InlineData("Select a business from the list", false)]
    [InlineData("Update your settings", false)]
    [InlineData("Delete from my account?", false)]
    public void Detector_recognises_SQL(string text, bool isSql) => Assert.Equal(isSql, SqlPattern().IsMatch(text));

    private static IEnumerable<(string Value, int Line)> StringContents(SyntaxNode root)
    {
        foreach (var token in root.DescendantTokens())
        {
            if (token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken)
                || token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken)
                || token.IsKind(SyntaxKind.Utf8StringLiteralToken))
            {
                yield return (token.ValueText, token.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
            }
        }
    }

    // SQL statements, not English: keyword followed by the structure that makes it a statement.
    [GeneratedRegex(
        @"(?ix) \b select \s+ (top\s*\(?\d+\)?\s+)? [\w\*\.\[\],\s@]+? \s+ from \s+ (dbo\.|\[?KB_|\[?sys\.|\#|@|\w+\s+(where|with|join)) " +
        @"| \b insert \s+ into \s+ (dbo\.|\[?KB_|\#|@) " +
        @"| \b update \s+ (dbo\.|\[?KB_)\S* \s+ set \s " +
        @"| \b delete \s+ from \s+ (dbo\.|\[?KB_|\#|@) " +
        @"| \b merge \s+ (into\s+)? (dbo\.|\[?KB_) " +
        @"| \b exec(ute)? \s* \(? \s* (dbo\.|sp_|KB_SP_|@) " +
        @"| \b truncate \s+ table \b " +
        @"| \b (create|alter|drop) \s+ (table|procedure|proc|function|view|login|user|database) \b ")]
    private static partial Regex SqlPattern();
}
