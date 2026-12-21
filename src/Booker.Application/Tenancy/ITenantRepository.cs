using Booker.Domain.Tenancy;

namespace Booker.Application.Tenancy;

public interface ITenantRepository
{
    Task<bool> IsSlugAvailableAsync(string slug, CancellationToken cancellationToken = default);

    Task<(int TenantId, Guid PublicId)> CreateAsync(NewTenant tenant, long ownerUserId, CancellationToken cancellationToken = default);

    Task<Tenant?> GetAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(int tenantId, long actorUserId, TenantDetails details, byte[] expectedRowVersion, CancellationToken cancellationToken = default);
}

public interface ITenantMembershipRepository
{
    Task<TenantMembership?> GetMembershipAsync(int tenantId, long userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BusinessSummary>> ListForUserAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Active members of a business: user id and display name only.</summary>
    Task<IReadOnlyList<(long UserId, string DisplayName)>> ListMembersAsync(int tenantId, CancellationToken cancellationToken = default);
}

public sealed record NewTenant(string Slug, string DisplayName, string TimeZoneId, string DefaultCulture, string CurrencyCode);

public sealed record TenantDetails(string DisplayName, string TimeZoneId, string DefaultCulture, string CurrencyCode);
