namespace Booker.Application.Tenancy;

public sealed class TenancyOptions
{
    public const string SectionName = "Localization";

    /// <summary>Supported UI cultures. The first is the default. Adding a language is configuration plus resources.</summary>
    public IList<string> SupportedCultures { get; } = new List<string>();

    public string DefaultCulture => SupportedCultures.Count > 0 ? SupportedCultures[0] : "en-GB";
}
