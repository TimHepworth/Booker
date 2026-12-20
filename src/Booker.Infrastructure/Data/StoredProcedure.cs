using System.Text.RegularExpressions;

namespace Booker.Infrastructure.Data;

/// <summary>
/// The name of a Booker stored procedure. This is the only thing the database executor can run:
/// there is deliberately no way to pass SQL text (spec §6, ADR-006).
/// </summary>
public readonly partial record struct StoredProcedure
{
    public StoredProcedure(string name)
    {
        if (name is null || !NamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid Booker stored procedure name. Expected dbo.KB_SP_<Entity>_<Action>.",
                nameof(name));
        }

        Name = name;
    }

    /// <summary>Schema-qualified name, for example dbo.KB_SP_Customer_Get.</summary>
    public string Name { get; }

    public override string ToString() => Name;

    [GeneratedRegex(@"^dbo\.KB_SP_[A-Z][A-Za-z0-9]*_[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
