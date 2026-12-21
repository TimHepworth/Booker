using Booker.Application.Tenancy;
using Booker.Domain.Tenancy;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class TenantMembershipRepository(IDatabaseExecutor db) : ITenantMembershipRepository
{
    public Task<TenantMembership?> GetMembershipAsync(int tenantId, long userId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(
            KbProcedures.TenantUser.GetMembership,
            async (reader, ct) =>
            {
                var header = await reader.ReadSingleOrDefaultAsync(r => new
                {
                    TenantId = r.GetInt32("TenantId"),
                    TenantUserId = r.GetInt64("TenantUserId"),
                    UserId = r.GetInt64("UserId"),
                    RoleCode = r.GetString("RoleCode"),
                    TenantDisplayName = r.GetString("TenantDisplayName"),
                    Slug = r.GetString("Slug"),
                    TimeZoneId = r.GetString("TimeZoneId"),
                    DefaultCulture = r.GetString("DefaultCulture"),
                    CurrencyCode = r.GetString("CurrencyCode"),
                }, ct).ConfigureAwait(false);
                var permissions = await reader.ReadAsync(r => r.GetString("Code"), ct).ConfigureAwait(false);

                return header is null
                    ? null
                    : new TenantMembership(header.TenantId, header.TenantUserId, header.UserId, header.RoleCode,
                        header.TenantDisplayName, header.Slug, header.TimeZoneId, header.DefaultCulture, header.CurrencyCode,
                        permissions.ToHashSet(StringComparer.Ordinal));
            },
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@UserId", userId),
            cancellationToken);

    public Task<IReadOnlyList<BusinessSummary>> ListForUserAsync(long userId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(
            KbProcedures.TenantUser.ListForUser,
            r => new BusinessSummary(r.GetInt32("TenantId"), r.GetGuid("PublicId"), r.GetString("DisplayName"), r.GetString("Slug"), r.GetString("RoleCode")),
            new ParameterBuilder().BigInt("@UserId", userId),
            cancellationToken);

    public Task<IReadOnlyList<(long UserId, string DisplayName)>> ListMembersAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.TenantUser.ListMembers, r => (r.GetInt64("UserId"), r.GetString("DisplayName")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);
}
