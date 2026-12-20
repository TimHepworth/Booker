namespace Booker.Domain.Tenancy;

/// <summary>A business (tenant) profile.</summary>
public sealed record Tenant(
    int TenantId,
    Guid PublicId,
    string Slug,
    string DisplayName,
    string TimeZoneId,
    string DefaultCulture,
    string CurrencyCode,
    string StatusCode,
    DateTime CreatedUtc,
    byte[] RowVersion);

/// <summary>A user's active membership of a business, with its permissions.</summary>
public sealed record TenantMembership(
    int TenantId,
    long TenantUserId,
    long UserId,
    string RoleCode,
    string TenantDisplayName,
    string Slug,
    string TimeZoneId,
    string DefaultCulture,
    string CurrencyCode,
    IReadOnlySet<string> Permissions);

/// <summary>A business the user can switch to.</summary>
public sealed record BusinessSummary(int TenantId, Guid PublicId, string DisplayName, string Slug, string RoleCode);
