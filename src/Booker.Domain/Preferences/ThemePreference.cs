namespace Booker.Domain.Preferences;

/// <summary>Colour mode preference. System follows the operating system (prefers-color-scheme).</summary>
public enum ThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public sealed record UserPreferences(long UserId, string? PreferredCulture, ThemePreference Theme, int? LastTenantId);
