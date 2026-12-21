using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Booker.DbMigrate;

/// <summary>A SQL command file: its batches (split on GO lines), SQLCMD variables and checksum.</summary>
public sealed partial class SqlScript
{
    private const string NoTransactionMarker = "-- kb:no-transaction";

    private SqlScript(string name, string text)
    {
        Name = name;
        Text = text;
        Checksum = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        UsesTransaction = !text.TrimStart().StartsWith(NoTransactionMarker, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Path relative to the database folder, with forward slashes (for example migrations/0002_Foundation_Schema.sql).</summary>
    public string Name { get; }

    /// <summary>File text with line endings normalised to LF, so Windows and Linux checkouts give the same checksum.</summary>
    public string Text { get; }

    /// <summary>SHA-256 of <see cref="Text"/>.</summary>
    public byte[] Checksum { get; }

    /// <summary>False when the file starts with "-- kb:no-transaction" (for example ALTER DATABASE).</summary>
    public bool UsesTransaction { get; }

    public static SqlScript Load(string databaseFolder, string path)
    {
        var name = Path.GetRelativePath(databaseFolder, path).Replace('\\', '/');
        return FromText(name, File.ReadAllText(path));
    }

    public static SqlScript FromText(string name, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new SqlScript(name, text.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>Batches with SQLCMD variables ($(Name)) replaced. Unknown variables are an error.</summary>
    public IReadOnlyList<SqlBatch> Batches(IReadOnlyDictionary<string, string>? variables = null)
    {
        var batches = new List<SqlBatch>();
        var lines = Text.Split('\n');
        var current = new StringBuilder();
        var startLine = 1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (GoLine().IsMatch(lines[i]))
            {
                Add(batches, current, startLine, variables);
                current.Clear();
                startLine = i + 2;
                continue;
            }

            current.Append(lines[i]).Append('\n');
        }

        Add(batches, current, startLine, variables);
        return batches;
    }

    private void Add(List<SqlBatch> batches, StringBuilder text, int startLine, IReadOnlyDictionary<string, string>? variables)
    {
        var sql = text.ToString();
        if (string.IsNullOrWhiteSpace(sql))
        {
            return;
        }

        sql = Variable().Replace(sql, m =>
            variables is not null && variables.TryGetValue(m.Groups["name"].Value, out var value)
                ? value
                : throw new InvalidOperationException($"{Name}: SQLCMD variable $({m.Groups["name"].Value}) has no value."));
        batches.Add(new SqlBatch(sql, startLine));
    }

    [GeneratedRegex(@"^\s*GO\s*(--.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GoLine();

    [GeneratedRegex(@"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)")]
    private static partial Regex Variable();
}

/// <summary>One batch of a script and the line it starts on (for error messages).</summary>
public sealed record SqlBatch(string Sql, int StartLine);
