using System.Globalization;
using System.Resources;
using Booker.Application.Configuration;
using Booker.Domain.Configuration;
using Booker.Web.Localization;

namespace Booker.Web.Configuration;

/// <summary>Platform default terms from SharedResource: Term.X.Singular and Term.X.Plural.</summary>
public sealed class ResourcePlatformTerminology : IPlatformTerminology
{
    private static readonly ResourceManager Resources =
        new("Booker.Web.Resources.Localization.SharedResource", typeof(SharedResource).Assembly);

    public TermForms? Find(string termKey, string culture)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        var singular = Resources.GetString(termKey + ".Singular", info);
        var plural = Resources.GetString(termKey + ".Plural", info);
        return singular is null || plural is null ? null : new TermForms(singular, plural);
    }
}
