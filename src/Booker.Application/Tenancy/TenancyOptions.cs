namespace Booker.Application.Tenancy;

public sealed class TenancyOptions
{
    public const string SectionName = "Localization";

    /// <summary>Used when configuration does not list cultures (and by the database updater to validate templates).</summary>
    public static readonly IReadOnlyList<string> DefaultSupportedCultures = ["en-GB", "fr-FR"];

    /// <summary>Supported UI cultures. The first is the default. Adding a language is configuration plus resources.</summary>
    public IList<string> SupportedCultures { get; } = new List<string>();

    public string DefaultCulture => SupportedCultures.Count > 0 ? SupportedCultures[0] : "en-GB";
}
