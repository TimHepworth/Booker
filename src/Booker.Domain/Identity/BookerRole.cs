namespace Booker.Domain.Identity;

/// <summary>
/// A platform-wide Identity role (for example PlatformAdministrator). Business roles are per
/// membership and are not Identity roles (ADR-008).
/// </summary>
public sealed class BookerRole
{
    public const string PlatformAdministrator = "PlatformAdministrator";

    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString();
}
