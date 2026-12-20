using Booker.Domain.Configuration;

namespace Booker.Application.Configuration;

/// <summary>The business's pinned template version and its own configuration layers.</summary>
public sealed record TenantConfigurationData(
    short? IndustryId,
    string? IndustryCode,
    int? TemplateVersionId,
    IReadOnlyDictionary<string, string> Overrides,
    TerminologySet TenantTerminology,
    TerminologySet IndustryTerminology);

/// <summary>Tenant-scoped configuration storage. Every call takes the tenant id from the server-side tenant context.</summary>
public interface ITenantConfigurationRepository
{
    Task<TenantConfigurationData> GetAsync(int tenantId, CancellationToken cancellationToken = default);

    /// <summary>Sets the industry, pins its current template version and copies the template's fields. Returns the version id.</summary>
    Task<int> ApplyTemplateAsync(int tenantId, long actorUserId, short industryId, CancellationToken cancellationToken = default);

    /// <summary>Saves an override, or removes it when <paramref name="valueJson"/> is null.</summary>
    Task SetOverrideAsync(int tenantId, long actorUserId, string path, string? valueJson, CancellationToken cancellationToken = default);

    /// <summary>Saves the business's wording for a term, or removes it when <paramref name="forms"/> is null.</summary>
    Task SetTerminologyAsync(int tenantId, long actorUserId, string termKey, string culture, TermForms? forms, CancellationToken cancellationToken = default);
}
