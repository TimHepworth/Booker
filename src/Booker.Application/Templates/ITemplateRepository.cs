namespace Booker.Application.Templates;

/// <summary>Platform storage of template versions (KB_SP_TemplateVersion_*).</summary>
public interface ITemplateRepository
{
    /// <summary>Stores a validated template version as a Draft (replacing an existing Draft) and returns its id.</summary>
    Task<int> ImportAsync(string sourceJson, byte[] sourceHash, CancellationToken cancellationToken = default);

    Task PublishAsync(int templateVersionId, long? publishedByUserId, CancellationToken cancellationToken = default);

    Task RetireAsync(int templateVersionId, long? retiredByUserId, CancellationToken cancellationToken = default);

    /// <summary>A version by number, or with no number the template's current published version.</summary>
    Task<TemplateVersionInfo?> FindAsync(string templateCode, int? versionNumber = null, CancellationToken cancellationToken = default);

    Task<TemplateSnapshot?> GetAsync(int templateVersionId, CancellationToken cancellationToken = default);

    /// <summary>The version's original JSON, exactly as imported.</summary>
    Task<string?> ExportAsync(int templateVersionId, CancellationToken cancellationToken = default);
}

public sealed record BusinessCategory(short BusinessCategoryId, string Code, int SortOrder);

/// <summary>An industry a business can choose. <see cref="IsAvailable"/> is false until its template has a published version.</summary>
public sealed record Industry(short IndustryId, string Code, string CategoryCode, int SortOrder, string? TemplateCode, int? CurrentTemplateVersionId)
{
    public bool IsAvailable => CurrentTemplateVersionId is not null;
}

public sealed record CapabilityRecord(short CapabilityId, string Code, string ParameterSchemaVersion, bool IsActive, IReadOnlyList<string> RequiredFeatureKeys);

/// <summary>Platform reference data: categories, industries, their names and the capability catalogue.</summary>
public interface IReferenceDataRepository
{
    Task<IReadOnlyList<BusinessCategory>> ListCategoriesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Industry>> ListIndustriesAsync(CancellationToken cancellationToken = default);

    /// <summary>Platform texts by culture and key (category and industry names).</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ListPlatformTranslationsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CapabilityRecord>> ListCapabilitiesAsync(CancellationToken cancellationToken = default);
}
