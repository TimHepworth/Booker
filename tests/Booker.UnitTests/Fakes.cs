using Booker.Application.Auditing;
using Booker.Application.Preferences;
using Booker.Application.Tenancy;
using Booker.Domain.Preferences;
using Booker.Domain.Tenancy;

namespace Booker.UnitTests;

internal sealed class FakeTenantRepository : ITenantRepository
{
    public HashSet<string> TakenSlugs { get; } = new(StringComparer.Ordinal);

    public List<(NewTenant Tenant, long Owner)> Created { get; } = [];

    public Task<bool> IsSlugAvailableAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult(!TakenSlugs.Contains(slug));

    public Task<(int TenantId, Guid PublicId)> CreateAsync(NewTenant tenant, long ownerUserId, CancellationToken cancellationToken = default)
    {
        Created.Add((tenant, ownerUserId));
        TakenSlugs.Add(tenant.Slug);
        return Task.FromResult((Created.Count, Guid.NewGuid()));
    }

    public Task<Tenant?> GetAsync(int tenantId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<byte[]> UpdateAsync(int tenantId, long actorUserId, TenantDetails details, byte[] expectedRowVersion, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class FakeMembershipRepository : ITenantMembershipRepository
{
    public List<TenantMembership> Memberships { get; } = [];

    public Task<TenantMembership?> GetMembershipAsync(int tenantId, long userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Memberships.FirstOrDefault(m => m.TenantId == tenantId && m.UserId == userId));

    public Task<IReadOnlyList<BusinessSummary>> ListForUserAsync(long userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BusinessSummary>>(Memberships.Where(m => m.UserId == userId)
            .Select(m => new BusinessSummary(m.TenantId, Guid.Empty, m.TenantDisplayName, m.Slug, m.RoleCode)).ToList());

    public Task<IReadOnlyList<(long UserId, string DisplayName)>> ListMembersAsync(int tenantId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<(long UserId, string DisplayName)>>(Memberships.Where(m => m.TenantId == tenantId)
            .Select(m => (m.UserId, "User " + m.UserId)).ToList());

    public static TenantMembership Member(int tenantId, long userId, params string[] permissions) =>
        new(tenantId, tenantId * 100 + userId, userId, TenantRoles.BusinessOwner, "Business " + tenantId, "business-" + tenantId,
            "Europe/London", "en-GB", "GBP", permissions.ToHashSet());
}

internal sealed class FakePreferenceRepository : IUserPreferenceRepository
{
    public Dictionary<long, UserPreferences> Stored { get; } = [];

    public Task<UserPreferences?> GetAsync(long userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stored.TryGetValue(userId, out var p) ? p : null);

    public Task SetAsync(long userId, string? culture, ThemePreference? theme, int? lastTenantId, CancellationToken cancellationToken = default)
    {
        var current = Stored.TryGetValue(userId, out var p) ? p : new UserPreferences(userId, null, ThemePreference.System, null);
        Stored[userId] = new UserPreferences(userId, culture ?? current.PreferredCulture, theme ?? current.Theme, lastTenantId ?? current.LastTenantId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeAuditLog : IAuditLogWriter
{
    public List<AuditEntry> Entries { get; } = [];

    public Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }
}
