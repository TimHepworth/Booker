using Booker.Application.Configuration;
using Booker.Domain.Configuration;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class TenantConfigurationRepository(IDatabaseExecutor db) : ITenantConfigurationRepository
{
    public Task<TenantConfigurationData> GetAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.TenantConfiguration.Get, async (reader, ct) =>
        {
            var tenant = await reader.ReadSingleOrDefaultAsync(r => (
                IndustryId: r.IsNull("IndustryId") ? (short?)null : r.GetInt16("IndustryId"),
                IndustryCode: r.GetNullableString("IndustryCode"),
                TemplateVersionId: r.GetNullableInt32("TemplateVersionId")), ct).ConfigureAwait(false);
            var overrides = await reader.ReadAsync(r => (Path: r.GetString("OverridePath"), Value: r.GetString("ValueJson")), ct).ConfigureAwait(false);
            var tenantTerms = await ReadTermsAsync(reader, ct).ConfigureAwait(false);
            var industryTerms = await ReadTermsAsync(reader, ct).ConfigureAwait(false);
            return new TenantConfigurationData(
                tenant.IndustryId, tenant.IndustryCode, tenant.TemplateVersionId,
                overrides.ToDictionary(o => o.Path, o => o.Value, StringComparer.Ordinal),
                tenantTerms, industryTerms);
        }, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> ApplyTemplateAsync(int tenantId, long actorUserId, short industryId, CancellationToken cancellationToken = default)
    {
        var id = await db.QuerySingleAsync(KbProcedures.TenantConfiguration.ApplyTemplate, r => r.GetInt32("TemplateVersionId"),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).SmallInt("@IndustryId", industryId),
            cancellationToken).ConfigureAwait(false);
        return id != 0 ? id : throw new InvalidOperationException($"{KbProcedures.TenantConfiguration.ApplyTemplate} returned no template version.");
    }

    public Task SetOverrideAsync(int tenantId, long actorUserId, string path, string? valueJson, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.TenantConfiguration.SetOverride,
            new ParameterBuilder()
                .Int("@TenantId", tenantId)
                .BigInt("@ActorUserId", actorUserId)
                .VarChar("@OverridePath", path, 200)
                .NVarChar("@ValueJson", valueJson, 400),
            cancellationToken);

    public Task SetTerminologyAsync(int tenantId, long actorUserId, string termKey, string culture, TermForms? forms, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.TenantConfiguration.SetTerminology,
            new ParameterBuilder()
                .Int("@TenantId", tenantId)
                .BigInt("@ActorUserId", actorUserId)
                .VarChar("@TermKey", termKey, 100)
                .VarChar("@Culture", culture, 10)
                .NVarChar("@Singular", forms?.Singular, 100)
                .NVarChar("@Plural", forms?.Plural, 100),
            cancellationToken);

    private static async Task<TerminologySet> ReadTermsAsync(MultiResultReader reader, CancellationToken ct)
    {
        var rows = await reader.ReadAsync(r => (
            Culture: r.GetString("Culture"), Key: r.GetString("TermKey"),
            Forms: new TermForms(r.GetString("Singular"), r.GetString("Plural"))), ct).ConfigureAwait(false);
        var set = new TerminologySet();
        foreach (var row in rows)
        {
            set.Add(row.Culture, row.Key, row.Forms);
        }

        return set;
    }
}
