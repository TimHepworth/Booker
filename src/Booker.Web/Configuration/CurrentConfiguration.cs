using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Domain.Configuration;

namespace Booker.Web.Configuration;

/// <summary>
/// The active business's resolved configuration and terms for the current request, loaded once per request.
/// Views use it as <c>@await Config.TermAsync("Term.Customer", plural: true)</c>.
/// </summary>
public sealed class CurrentConfiguration(ITenantContext tenant, ConfigurationResolver resolver, TerminologyService terminology)
{
    private ResolvedConfiguration? _configuration;
    private bool _loaded;

    public async Task<ResolvedConfiguration?> GetAsync(CancellationToken cancellationToken = default)
    {
        if (!_loaded)
        {
            _configuration = tenant.HasTenant ? await resolver.ResolveAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false) : null;
            _loaded = true;
        }

        return _configuration;
    }

    public async Task<ResolvedTerm> ResolveTermAsync(string termKey, CancellationToken cancellationToken = default) =>
        terminology.Resolve(await GetAsync(cancellationToken).ConfigureAwait(false), termKey, CultureInfo.CurrentUICulture.Name);

    public async Task<string> TermAsync(string termKey, bool plural = false, CancellationToken cancellationToken = default)
    {
        var term = await ResolveTermAsync(termKey, cancellationToken).ConfigureAwait(false);
        return plural ? term.Forms.Plural : term.Forms.Singular;
    }
}
