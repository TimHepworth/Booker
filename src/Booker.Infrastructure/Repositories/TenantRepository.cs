using Booker.Application.Tenancy;
using Booker.Domain.Tenancy;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class TenantRepository(IDatabaseExecutor db) : ITenantRepository
{
    public async Task<bool> IsSlugAvailableAsync(string slug, CancellationToken cancellationToken = default) =>
        await db.ExecuteScalarAsync<bool>(KbProcedures.Tenant.IsSlugAvailable,
            new ParameterBuilder().VarChar("@Slug", slug, 80), cancellationToken).ConfigureAwait(false);

    public async Task<(int TenantId, Guid PublicId)> CreateAsync(NewTenant tenant, long ownerUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var p = new ParameterBuilder()
            .BigInt("@ActorUserId", ownerUserId)
            .VarChar("@Slug", tenant.Slug, 80)
            .NVarChar("@DisplayName", tenant.DisplayName, 200)
            .VarChar("@TimeZoneId", tenant.TimeZoneId, 64)
            .VarChar("@DefaultCulture", tenant.DefaultCulture, 10)
            .Char("@CurrencyCode", tenant.CurrencyCode, 3)
            .OutputInt("@TenantId")
            .OutputUniqueIdentifier("@PublicId");
        await db.ExecuteNonQueryAsync(KbProcedures.Tenant.Create, p, cancellationToken).ConfigureAwait(false);
        return (p.GetOutput<int>("@TenantId"), p.GetOutput<Guid>("@PublicId"));
    }

    public Task<Tenant?> GetAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.Tenant.Get, Map, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<byte[]> UpdateAsync(int tenantId, long actorUserId, TenantDetails details, byte[] expectedRowVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(details);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@DisplayName", details.DisplayName, 200)
            .VarChar("@TimeZoneId", details.TimeZoneId, 64)
            .VarChar("@DefaultCulture", details.DefaultCulture, 10)
            .Char("@CurrencyCode", details.CurrencyCode, 3);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Tenant.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return rowVersion ?? throw new InvalidOperationException($"{KbProcedures.Tenant.Update} returned no row version.");
    }

    private static Tenant Map(DbRecord r) => new(
        r.GetInt32("TenantId"),
        r.GetGuid("PublicId"),
        r.GetString("Slug"),
        r.GetString("DisplayName"),
        r.GetString("TimeZoneId"),
        r.GetString("DefaultCulture"),
        r.GetString("CurrencyCode"),
        r.GetString("StatusCode"),
        r.GetUtcDateTime("CreatedUtc"),
        r.GetBytes("RowVersion"));
}
