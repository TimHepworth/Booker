namespace Booker.Domain.Tenancy;

/// <summary>
/// ISO 4217 currencies a business can charge in. Currency is stored explicitly and is never
/// inferred from language (spec §20).
/// </summary>
public static class Currencies
{
    public const string Gbp = "GBP";
    public const string Eur = "EUR";

    public static IReadOnlyList<string> Supported { get; } = [Gbp, Eur];

    public static bool IsSupported(string? code) => code is not null && Supported.Contains(code, StringComparer.Ordinal);
}
