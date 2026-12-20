using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Microsoft.Extensions.Options;

namespace Booker.Application.Configuration;

/// <summary>The platform's default wording for terms (Term.* resources in the web project).</summary>
public interface IPlatformTerminology
{
    TermForms? Find(string termKey, string culture);
}

/// <summary>
/// Resolves terms such as Term.Customer (ARCHITECTURE §8). Fallback order: the business's own wording, then the
/// industry's, then the template's, then the platform default, all in the requested culture. If no layer has the
/// term in that culture, the same layers are tried in the default culture, and finally the key itself is shown.
/// </summary>
public sealed class TerminologyService(IPlatformTerminology platform, IOptions<TenancyOptions> tenancy)
{
    public ResolvedTerm Resolve(ResolvedConfiguration? configuration, string termKey, string culture)
    {
        ArgumentNullException.ThrowIfNull(termKey);
        ArgumentNullException.ThrowIfNull(culture);
        var defaultCulture = tenancy.Value.DefaultCulture;
        foreach (var candidate in culture.Equals(defaultCulture, StringComparison.OrdinalIgnoreCase) ? [culture] : new[] { culture, defaultCulture })
        {
            if (configuration is not null)
            {
                if (configuration.TenantTerminology.Find(candidate, termKey) is { } tenant)
                {
                    return new ResolvedTerm(termKey, tenant, TerminologySource.Tenant, candidate);
                }

                if (configuration.IndustryTerminology.Find(candidate, termKey) is { } industry)
                {
                    return new ResolvedTerm(termKey, industry, TerminologySource.Industry, candidate);
                }

                if (configuration.Template.Terminology.Find(candidate, termKey) is { } template)
                {
                    return new ResolvedTerm(termKey, template, TerminologySource.Template, candidate);
                }
            }

            if (platform.Find(termKey, candidate) is { } platformTerm)
            {
                return new ResolvedTerm(termKey, platformTerm, TerminologySource.Platform, candidate);
            }
        }

        return new ResolvedTerm(termKey, new TermForms(termKey, termKey), TerminologySource.Platform, culture);
    }
}
