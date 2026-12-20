using Booker.Domain.Preferences;

namespace Booker.Application.Preferences;

public interface IUserPreferenceRepository
{
    Task<UserPreferences?> GetAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Saves preferences. Null arguments leave stored values unchanged.</summary>
    Task SetAsync(long userId, string? culture, ThemePreference? theme, int? lastTenantId, CancellationToken cancellationToken = default);
}
