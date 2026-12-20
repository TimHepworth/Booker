using System.Text.Json.Nodes;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace Booker.Application.Configuration;

/// <summary>
/// Changes to a business's configuration: choosing its industry, overriding the settings its template allows,
/// and its own wording for terms. Every change evicts the business's cached configuration on this server.
/// </summary>
public sealed class TenantConfigurationService(
    ITenantConfigurationRepository repository,
    ITemplateRepository templates,
    TemplateCatalog catalog,
    TemplateValidator validator,
    ConfigurationResolver resolver,
    IOptions<TenancyOptions> tenancy)
{
    public async Task<int> ApplyIndustryAsync(int tenantId, long actorUserId, short industryId, CancellationToken cancellationToken = default)
    {
        var industries = await catalog.ListIndustriesAsync(cancellationToken).ConfigureAwait(false);
        if (!industries.Any(i => i.IndustryId == industryId))
        {
            throw new DomainValidationException("IndustryNotAvailable");
        }

        var versionId = await repository.ApplyTemplateAsync(tenantId, actorUserId, industryId, cancellationToken).ConfigureAwait(false);
        resolver.Evict(tenantId);
        return versionId;
    }

    /// <summary>
    /// Saves an override of a template setting (or removes it when <paramref name="valueJson"/> is null). The path
    /// must be one the pinned template declares overridable, and the template with every override applied must
    /// still pass the template validator.
    /// </summary>
    public async Task SetOverrideAsync(int tenantId, long actorUserId, string path, string? valueJson, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        var data = await repository.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (data.TemplateVersionId is not { } versionId)
        {
            throw new DomainValidationException("TemplateNotApplied");
        }

        var template = await catalog.GetVersionAsync(versionId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException();
        if (path.StartsWith("terminology.", StringComparison.Ordinal) || !template.AllowsOverride(path))
        {
            throw new DomainValidationException("OverrideNotAllowed");
        }

        if (valueJson is not null)
        {
            JsonNode? value;
            try
            {
                value = JsonNode.Parse(valueJson);
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new DomainValidationException("OverrideInvalid", ex);
            }

            if (value is null or JsonObject || valueJson.Length > 400)
            {
                throw new DomainValidationException("OverrideInvalid");
            }

            valueJson = value.ToJsonString();
            var source = await templates.ExportAsync(versionId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
            var overrides = new Dictionary<string, string>(data.Overrides, StringComparer.Ordinal) { [path] = valueJson };
            var applied = OverrideApplier.ApplyToSource(JsonNode.Parse(source)!.AsObject(), overrides);
            var result = validator.Validate(applied.ToJsonString());
            if (!result.IsValid)
            {
                throw new DomainValidationException("OverrideInvalid", new TemplateValidationException(result.Errors));
            }
        }

        await repository.SetOverrideAsync(tenantId, actorUserId, path, valueJson, cancellationToken).ConfigureAwait(false);
        resolver.Evict(tenantId);
    }

    /// <summary>Saves the business's own singular and plural for a term, or removes it when <paramref name="forms"/> is null.</summary>
    public async Task SetTermAsync(int tenantId, long actorUserId, string termKey, string culture, TermForms? forms, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(termKey);
        ArgumentNullException.ThrowIfNull(culture);
        if (!TemplateValidator.IsTermKey(termKey))
        {
            throw new DomainValidationException("TermKeyInvalid");
        }

        if (!tenancy.Value.SupportedCultures.Contains(culture, StringComparer.OrdinalIgnoreCase))
        {
            throw new DomainValidationException("CultureUnsupported");
        }

        if (forms is not null)
        {
            forms = new TermForms(forms.Singular.Trim(), forms.Plural.Trim());
            if (forms.Singular.Length is 0 or > TemplateValidator.MaxTermLength || forms.Plural.Length is 0 or > TemplateValidator.MaxTermLength)
            {
                throw new DomainValidationException("TermFormsRequired");
            }
        }

        var configuration = await resolver.ResolveAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new DomainValidationException("TemplateNotApplied");
        if (!configuration.Template.AllowsOverride("terminology." + termKey))
        {
            throw new DomainValidationException("OverrideNotAllowed");
        }

        await repository.SetTerminologyAsync(tenantId, actorUserId, termKey, culture, forms, cancellationToken).ConfigureAwait(false);
        resolver.Evict(tenantId);
    }
}
