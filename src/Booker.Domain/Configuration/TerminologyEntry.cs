namespace Booker.Domain.Configuration;

/// <summary>Singular and plural forms of one term in one culture.</summary>
public sealed record TermForms(string Singular, string Plural);

/// <summary>Where a term came from, in fallback order (ARCHITECTURE §8).</summary>
public enum TerminologySource
{
    Tenant,
    Industry,
    Template,
    Platform,
}

/// <summary>A resolved term and the layer it came from.</summary>
public sealed record ResolvedTerm(string Key, TermForms Forms, TerminologySource Source, string Culture);

/// <summary>Terms of one layer (business, industry or template), by culture and then by key.</summary>
public sealed class TerminologySet
{
    private readonly Dictionary<string, Dictionary<string, TermForms>> _byCulture = new(StringComparer.OrdinalIgnoreCase);

    public static TerminologySet Empty { get; } = new();

    public bool IsEmpty => _byCulture.Count == 0;

    public IEnumerable<string> Cultures => _byCulture.Keys;

    public void Add(string culture, string key, TermForms forms)
    {
        ArgumentNullException.ThrowIfNull(culture);
        ArgumentNullException.ThrowIfNull(key);
        if (!_byCulture.TryGetValue(culture, out var terms))
        {
            terms = new Dictionary<string, TermForms>(StringComparer.Ordinal);
            _byCulture[culture] = terms;
        }

        terms[key] = forms;
    }

    public TermForms? Find(string culture, string key) =>
        _byCulture.TryGetValue(culture, out var terms) && terms.TryGetValue(key, out var forms) ? forms : null;

    public IReadOnlyDictionary<string, TermForms> ForCulture(string culture) =>
        _byCulture.TryGetValue(culture, out var terms) ? terms : new Dictionary<string, TermForms>();
}
