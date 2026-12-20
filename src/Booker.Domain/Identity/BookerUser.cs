namespace Booker.Domain.Identity;

/// <summary>
/// An Identity user. Persisted in KB_Users through KB_SP_User_* procedures by the custom user store.
/// A user may belong to several businesses (tenants) through memberships.
/// </summary>
public sealed class BookerUser
{
    public long Id { get; set; }
    public Guid PublicId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string NormalizedUserName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? NormalizedEmail { get; set; }
    public bool EmailConfirmed { get; set; }
    public string? PasswordHash { get; set; }
    public string? SecurityStamp { get; set; }
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString();
    public string? PhoneNumber { get; set; }
    public bool PhoneNumberConfirmed { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public bool LockoutEnabled { get; set; } = true;
    public int AccessFailedCount { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
}
