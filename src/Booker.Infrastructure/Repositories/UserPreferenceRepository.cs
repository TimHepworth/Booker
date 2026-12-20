using Booker.Application.Preferences;
using Booker.Domain.Preferences;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class UserPreferenceRepository(IDatabaseExecutor db) : IUserPreferenceRepository
{
    public Task<UserPreferences?> GetAsync(long userId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(
            KbProcedures.UserPreference.Get,
            r => new UserPreferences(
                r.GetInt64("UserId"),
                r.GetNullableString("PreferredCulture"),
                Enum.Parse<ThemePreference>(r.GetString("PreferredTheme")),
                r.GetNullableInt32("LastTenantId")),
            new ParameterBuilder().BigInt("@UserId", userId),
            cancellationToken);

    public Task SetAsync(long userId, string? culture, ThemePreference? theme, int? lastTenantId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(
            KbProcedures.UserPreference.Set,
            new ParameterBuilder()
                .BigInt("@UserId", userId)
                .VarChar("@PreferredCulture", culture, 10)
                .VarChar("@PreferredTheme", theme?.ToString(), 10)
                .Int("@LastTenantId", lastTenantId),
            cancellationToken);
}
