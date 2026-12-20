using Booker.Application.Templates;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class ReferenceDataRepository(IDatabaseExecutor db) : IReferenceDataRepository
{
    public Task<IReadOnlyList<BusinessCategory>> ListCategoriesAsync(CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.ReferenceData.BusinessCategoryList,
            r => new BusinessCategory(r.GetInt16("BusinessCategoryId"), r.GetString("Code"), r.GetInt16("SortOrder")),
            cancellationToken: cancellationToken);

    public Task<IReadOnlyList<Industry>> ListIndustriesAsync(CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.ReferenceData.IndustryList,
            r => new Industry(r.GetInt16("IndustryId"), r.GetString("Code"), r.GetString("CategoryCode"), r.GetInt16("SortOrder"),
                r.GetNullableString("TemplateCode"), r.GetNullableInt32("CurrentPublishedVersionId")),
            cancellationToken: cancellationToken);

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ListPlatformTranslationsAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync(KbProcedures.ReferenceData.PlatformTranslationList,
            r => (Culture: r.GetString("Culture"), Key: r.GetString("TextKey"), Text: r.GetString("TextValue")),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(t => t.Culture, StringComparer.OrdinalIgnoreCase).ToDictionary(
            g => g.Key,
            g => (IReadOnlyDictionary<string, string>)g.ToDictionary(t => t.Key, t => t.Text, StringComparer.Ordinal),
            StringComparer.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyList<CapabilityRecord>> ListCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.ReferenceData.CapabilityList, async (reader, ct) =>
        {
            var capabilities = await reader.ReadAsync(r => (
                Id: r.GetInt16("CapabilityId"), Code: r.GetString("Code"),
                Schema: r.GetString("ParameterSchemaVersion"), Active: r.GetBoolean("IsActive")), ct).ConfigureAwait(false);
            var features = await reader.ReadAsync(r => (Code: r.GetString("CapabilityCode"), Feature: r.GetString("FeatureKey")), ct).ConfigureAwait(false);
            return (IReadOnlyList<CapabilityRecord>)[.. capabilities.Select(c => new CapabilityRecord(c.Id, c.Code, c.Schema, c.Active,
                [.. features.Where(f => f.Code == c.Code).Select(f => f.Feature)]))];
        }, cancellationToken: cancellationToken);
}
