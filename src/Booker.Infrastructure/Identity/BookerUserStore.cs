using System.Globalization;
using System.Security.Claims;
using Booker.Domain.Exceptions;
using Booker.Domain.Identity;
using Booker.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;

namespace Booker.Infrastructure.Identity;

/// <summary>
/// ASP.NET Core Identity user store backed by KB_SP_ stored procedures (spec §8, ADR-008).
/// Password hashing, token generation and lockout rules stay with Identity's standard components.
/// </summary>
public sealed class BookerUserStore(IDatabaseExecutor db, IdentityErrorDescriber? describer = null) :
    IUserPasswordStore<BookerUser>,
    IUserEmailStore<BookerUser>,
    IUserSecurityStampStore<BookerUser>,
    IUserLockoutStore<BookerUser>,
    IUserTwoFactorStore<BookerUser>,
    IUserAuthenticatorKeyStore<BookerUser>,
    IUserTwoFactorRecoveryCodeStore<BookerUser>,
    IUserPhoneNumberStore<BookerUser>,
    IUserClaimStore<BookerUser>,
    IUserLoginStore<BookerUser>,
    IUserAuthenticationTokenStore<BookerUser>,
    IUserRoleStore<BookerUser>
{
    internal const string InternalLoginProvider = "[BookerUserStore]";
    internal const string AuthenticatorKeyTokenName = "AuthenticatorKey";
    internal const string RecoveryCodeTokenName = "RecoveryCodes";

    private readonly IdentityErrorDescriber _describer = describer ?? new IdentityErrorDescriber();

    // ---- IUserStore ----------------------------------------------------------------------

    public Task<string> GetUserIdAsync(BookerUser user, CancellationToken cancellationToken) =>
        Task.FromResult(NotNull(user).Id.ToString(CultureInfo.InvariantCulture));

    public Task<string?> GetUserNameAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult<string?>(NotNull(user).UserName);

    public Task SetUserNameAsync(BookerUser user, string? userName, CancellationToken cancellationToken)
    {
        NotNull(user).UserName = userName ?? string.Empty;
        return Task.CompletedTask;
    }

    public Task<string?> GetNormalizedUserNameAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult<string?>(NotNull(user).NormalizedUserName);

    public Task SetNormalizedUserNameAsync(BookerUser user, string? normalizedName, CancellationToken cancellationToken)
    {
        NotNull(user).NormalizedUserName = normalizedName ?? string.Empty;
        return Task.CompletedTask;
    }

    public async Task<IdentityResult> CreateAsync(BookerUser user, CancellationToken cancellationToken)
    {
        NotNull(user);
        var p = new ParameterBuilder()
            .NVarChar("@UserName", user.UserName, 256)
            .NVarChar("@NormalizedUserName", user.NormalizedUserName, 256)
            .NVarChar("@Email", user.Email, 256)
            .NVarChar("@NormalizedEmail", user.NormalizedEmail, 256)
            .Bit("@EmailConfirmed", user.EmailConfirmed)
            .NVarChar("@PasswordHash", user.PasswordHash, 512)
            .NVarChar("@SecurityStamp", user.SecurityStamp, 256)
            .NVarChar("@ConcurrencyStamp", user.ConcurrencyStamp, 256)
            .NVarChar("@PhoneNumber", user.PhoneNumber, 50)
            .Bit("@PhoneNumberConfirmed", user.PhoneNumberConfirmed)
            .Bit("@TwoFactorEnabled", user.TwoFactorEnabled)
            .DateTimeOffset("@LockoutEndUtc", user.LockoutEnd)
            .Bit("@LockoutEnabled", user.LockoutEnabled)
            .Int("@AccessFailedCount", user.AccessFailedCount)
            .NVarChar("@DisplayName", string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName : user.DisplayName, 200)
            .OutputBigInt("@UserId")
            .OutputUniqueIdentifier("@PublicId");
        try
        {
            await db.ExecuteNonQueryAsync(KbProcedures.User.Create, p, cancellationToken).ConfigureAwait(false);
        }
        catch (DuplicateKeyException ex)
        {
            return IdentityResult.Failed(ex.ConstraintName.Contains("Email", StringComparison.OrdinalIgnoreCase)
                ? _describer.DuplicateEmail(user.Email ?? string.Empty)
                : _describer.DuplicateUserName(user.UserName));
        }

        user.Id = p.GetOutput<long>("@UserId");
        user.PublicId = p.GetOutput<Guid>("@PublicId");
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> UpdateAsync(BookerUser user, CancellationToken cancellationToken)
    {
        NotNull(user);
        var expected = user.ConcurrencyStamp;
        var next = Guid.NewGuid().ToString();
        var p = new ParameterBuilder()
            .BigInt("@UserId", user.Id)
            .NVarChar("@ExpectedConcurrencyStamp", expected, 256)
            .NVarChar("@UserName", user.UserName, 256)
            .NVarChar("@NormalizedUserName", user.NormalizedUserName, 256)
            .NVarChar("@Email", user.Email, 256)
            .NVarChar("@NormalizedEmail", user.NormalizedEmail, 256)
            .Bit("@EmailConfirmed", user.EmailConfirmed)
            .NVarChar("@PasswordHash", user.PasswordHash, 512)
            .NVarChar("@SecurityStamp", user.SecurityStamp, 256)
            .NVarChar("@NewConcurrencyStamp", next, 256)
            .NVarChar("@PhoneNumber", user.PhoneNumber, 50)
            .Bit("@PhoneNumberConfirmed", user.PhoneNumberConfirmed)
            .Bit("@TwoFactorEnabled", user.TwoFactorEnabled)
            .DateTimeOffset("@LockoutEndUtc", user.LockoutEnd)
            .Bit("@LockoutEnabled", user.LockoutEnabled)
            .Int("@AccessFailedCount", user.AccessFailedCount)
            .NVarChar("@DisplayName", user.DisplayName, 200);
        try
        {
            await db.ExecuteNonQueryAsync(KbProcedures.User.Update, p, cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return IdentityResult.Failed(_describer.ConcurrencyFailure());
        }
        catch (DuplicateKeyException ex)
        {
            return IdentityResult.Failed(ex.ConstraintName.Contains("Email", StringComparison.OrdinalIgnoreCase)
                ? _describer.DuplicateEmail(user.Email ?? string.Empty)
                : _describer.DuplicateUserName(user.UserName));
        }

        user.ConcurrencyStamp = next;
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> DeleteAsync(BookerUser user, CancellationToken cancellationToken)
    {
        NotNull(user);
        try
        {
            await db.ExecuteNonQueryAsync(KbProcedures.User.Delete,
                new ParameterBuilder().BigInt("@UserId", user.Id).NVarChar("@ExpectedConcurrencyStamp", user.ConcurrencyStamp, 256),
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return IdentityResult.Failed(_describer.ConcurrencyFailure());
        }
        catch (DomainValidationException ex)
        {
            return IdentityResult.Failed(new IdentityError { Code = ex.ReasonCode, Description = ex.ReasonCode });
        }

        return IdentityResult.Success;
    }

    public Task<BookerUser?> FindByIdAsync(string userId, CancellationToken cancellationToken)
    {
        if (!long.TryParse(userId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return Task.FromResult<BookerUser?>(null);
        }

        return db.QuerySingleAsync(KbProcedures.User.GetById, MapUser, new ParameterBuilder().BigInt("@UserId", id), cancellationToken);
    }

    public Task<BookerUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
        db.QuerySingleAsync(KbProcedures.User.GetByNormalizedUserName, MapUser,
            new ParameterBuilder().NVarChar("@NormalizedUserName", normalizedUserName, 256), cancellationToken);

    // ---- IUserPasswordStore --------------------------------------------------------------

    public Task SetPasswordHashAsync(BookerUser user, string? passwordHash, CancellationToken cancellationToken)
    {
        NotNull(user).PasswordHash = passwordHash;
        return Task.CompletedTask;
    }

    public Task<string?> GetPasswordHashAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).PasswordHash);

    public Task<bool> HasPasswordAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).PasswordHash is not null);

    // ---- IUserEmailStore -----------------------------------------------------------------

    public Task SetEmailAsync(BookerUser user, string? email, CancellationToken cancellationToken)
    {
        NotNull(user).Email = email;
        return Task.CompletedTask;
    }

    public Task<string?> GetEmailAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).Email);

    public Task<bool> GetEmailConfirmedAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).EmailConfirmed);

    public Task SetEmailConfirmedAsync(BookerUser user, bool confirmed, CancellationToken cancellationToken)
    {
        NotNull(user).EmailConfirmed = confirmed;
        return Task.CompletedTask;
    }

    public Task<BookerUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        db.QuerySingleAsync(KbProcedures.User.GetByNormalizedEmail, MapUser,
            new ParameterBuilder().NVarChar("@NormalizedEmail", normalizedEmail, 256), cancellationToken);

    public Task<string?> GetNormalizedEmailAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).NormalizedEmail);

    public Task SetNormalizedEmailAsync(BookerUser user, string? normalizedEmail, CancellationToken cancellationToken)
    {
        NotNull(user).NormalizedEmail = normalizedEmail;
        return Task.CompletedTask;
    }

    // ---- IUserSecurityStampStore ---------------------------------------------------------

    public Task SetSecurityStampAsync(BookerUser user, string stamp, CancellationToken cancellationToken)
    {
        NotNull(user).SecurityStamp = stamp;
        return Task.CompletedTask;
    }

    public Task<string?> GetSecurityStampAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).SecurityStamp);

    // ---- IUserLockoutStore ---------------------------------------------------------------

    public Task<DateTimeOffset?> GetLockoutEndDateAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).LockoutEnd);

    public Task SetLockoutEndDateAsync(BookerUser user, DateTimeOffset? lockoutEnd, CancellationToken cancellationToken)
    {
        NotNull(user).LockoutEnd = lockoutEnd;
        return Task.CompletedTask;
    }

    public Task<int> IncrementAccessFailedCountAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(++NotNull(user).AccessFailedCount);

    public Task ResetAccessFailedCountAsync(BookerUser user, CancellationToken cancellationToken)
    {
        NotNull(user).AccessFailedCount = 0;
        return Task.CompletedTask;
    }

    public Task<int> GetAccessFailedCountAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).AccessFailedCount);

    public Task<bool> GetLockoutEnabledAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).LockoutEnabled);

    public Task SetLockoutEnabledAsync(BookerUser user, bool enabled, CancellationToken cancellationToken)
    {
        NotNull(user).LockoutEnabled = enabled;
        return Task.CompletedTask;
    }

    // ---- IUserTwoFactorStore / authenticator / recovery codes ----------------------------

    public Task SetTwoFactorEnabledAsync(BookerUser user, bool enabled, CancellationToken cancellationToken)
    {
        NotNull(user).TwoFactorEnabled = enabled;
        return Task.CompletedTask;
    }

    public Task<bool> GetTwoFactorEnabledAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).TwoFactorEnabled);

    public Task SetAuthenticatorKeyAsync(BookerUser user, string key, CancellationToken cancellationToken) =>
        SetTokenAsync(user, InternalLoginProvider, AuthenticatorKeyTokenName, key, cancellationToken);

    public Task<string?> GetAuthenticatorKeyAsync(BookerUser user, CancellationToken cancellationToken) =>
        GetTokenAsync(user, InternalLoginProvider, AuthenticatorKeyTokenName, cancellationToken);

    public Task ReplaceCodesAsync(BookerUser user, IEnumerable<string> recoveryCodes, CancellationToken cancellationToken) =>
        SetTokenAsync(user, InternalLoginProvider, RecoveryCodeTokenName, string.Join(";", recoveryCodes), cancellationToken);

    public async Task<bool> RedeemCodeAsync(BookerUser user, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        var codes = await GetRecoveryCodesAsync(user, cancellationToken).ConfigureAwait(false);
        if (!codes.Contains(code, StringComparer.Ordinal))
        {
            return false;
        }

        await ReplaceCodesAsync(user, codes.Where(c => c != code), cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<int> CountCodesAsync(BookerUser user, CancellationToken cancellationToken) =>
        (await GetRecoveryCodesAsync(user, cancellationToken).ConfigureAwait(false)).Count;

    private async Task<IReadOnlyList<string>> GetRecoveryCodesAsync(BookerUser user, CancellationToken cancellationToken)
    {
        var merged = await GetTokenAsync(user, InternalLoginProvider, RecoveryCodeTokenName, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        return merged.Split(';', StringSplitOptions.RemoveEmptyEntries);
    }

    // ---- IUserPhoneNumberStore -----------------------------------------------------------

    public Task SetPhoneNumberAsync(BookerUser user, string? phoneNumber, CancellationToken cancellationToken)
    {
        NotNull(user).PhoneNumber = phoneNumber;
        return Task.CompletedTask;
    }

    public Task<string?> GetPhoneNumberAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).PhoneNumber);

    public Task<bool> GetPhoneNumberConfirmedAsync(BookerUser user, CancellationToken cancellationToken) => Task.FromResult(NotNull(user).PhoneNumberConfirmed);

    public Task SetPhoneNumberConfirmedAsync(BookerUser user, bool confirmed, CancellationToken cancellationToken)
    {
        NotNull(user).PhoneNumberConfirmed = confirmed;
        return Task.CompletedTask;
    }

    // ---- IUserClaimStore -----------------------------------------------------------------

    public async Task<IList<Claim>> GetClaimsAsync(BookerUser user, CancellationToken cancellationToken)
    {
        var claims = await db.QueryAsync(KbProcedures.UserClaim.List,
            r => new Claim(r.GetString("ClaimType"), r.GetNullableString("ClaimValue") ?? string.Empty),
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id), cancellationToken).ConfigureAwait(false);
        return claims.ToList();
    }

    public async Task AddClaimsAsync(BookerUser user, IEnumerable<Claim> claims, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claims);
        foreach (var claim in claims)
        {
            await db.ExecuteNonQueryAsync(KbProcedures.UserClaim.Add,
                new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@ClaimType", claim.Type, 256).NVarChar("@ClaimValue", claim.Value, 1024),
                cancellationToken).ConfigureAwait(false);
        }
    }

    public Task ReplaceClaimAsync(BookerUser user, Claim claim, Claim newClaim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(newClaim);
        return db.ExecuteNonQueryAsync(KbProcedures.UserClaim.Replace,
            new ParameterBuilder()
                .BigInt("@UserId", NotNull(user).Id)
                .NVarChar("@ClaimType", claim.Type, 256).NVarChar("@ClaimValue", claim.Value, 1024)
                .NVarChar("@NewClaimType", newClaim.Type, 256).NVarChar("@NewClaimValue", newClaim.Value, 1024),
            cancellationToken);
    }

    public async Task RemoveClaimsAsync(BookerUser user, IEnumerable<Claim> claims, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claims);
        foreach (var claim in claims)
        {
            await db.ExecuteNonQueryAsync(KbProcedures.UserClaim.Remove,
                new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@ClaimType", claim.Type, 256).NVarChar("@ClaimValue", claim.Value, 1024),
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<IList<BookerUser>> GetUsersForClaimAsync(Claim claim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        var users = await db.QueryAsync(KbProcedures.UserClaim.ListUsersForClaim, MapUser,
            new ParameterBuilder().NVarChar("@ClaimType", claim.Type, 256).NVarChar("@ClaimValue", claim.Value, 1024),
            cancellationToken).ConfigureAwait(false);
        return users.ToList();
    }

    // ---- IUserLoginStore -----------------------------------------------------------------

    public Task AddLoginAsync(BookerUser user, UserLoginInfo login, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(login);
        return db.ExecuteNonQueryAsync(KbProcedures.UserLogin.Add,
            new ParameterBuilder()
                .BigInt("@UserId", NotNull(user).Id)
                .NVarChar("@LoginProvider", login.LoginProvider, 128)
                .NVarChar("@ProviderKey", login.ProviderKey, 256)
                .NVarChar("@ProviderDisplayName", login.ProviderDisplayName, 256),
            cancellationToken);
    }

    public Task RemoveLoginAsync(BookerUser user, string loginProvider, string providerKey, CancellationToken cancellationToken) =>
        db.ExecuteNonQueryAsync(KbProcedures.UserLogin.Remove,
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@LoginProvider", loginProvider, 128).NVarChar("@ProviderKey", providerKey, 256),
            cancellationToken);

    public async Task<IList<UserLoginInfo>> GetLoginsAsync(BookerUser user, CancellationToken cancellationToken)
    {
        var logins = await db.QueryAsync(KbProcedures.UserLogin.List,
            r => new UserLoginInfo(r.GetString("LoginProvider"), r.GetString("ProviderKey"), r.GetNullableString("ProviderDisplayName")),
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id), cancellationToken).ConfigureAwait(false);
        return logins.ToList();
    }

    public async Task<BookerUser?> FindByLoginAsync(string loginProvider, string providerKey, CancellationToken cancellationToken)
    {
        var userId = await db.QuerySingleAsync(KbProcedures.UserLogin.Find, r => (long?)r.GetInt64("UserId"),
            new ParameterBuilder().NVarChar("@LoginProvider", loginProvider, 128).NVarChar("@ProviderKey", providerKey, 256),
            cancellationToken).ConfigureAwait(false);
        return userId is null
            ? null
            : await FindByIdAsync(userId.Value.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    // ---- IUserAuthenticationTokenStore ---------------------------------------------------

    public Task SetTokenAsync(BookerUser user, string loginProvider, string name, string? value, CancellationToken cancellationToken) =>
        db.ExecuteNonQueryAsync(KbProcedures.UserToken.Set,
            new ParameterBuilder()
                .BigInt("@UserId", NotNull(user).Id)
                .NVarChar("@LoginProvider", loginProvider, 128)
                .NVarChar("@Name", name, 128)
                .NVarChar("@Value", value, -1),
            cancellationToken);

    public Task RemoveTokenAsync(BookerUser user, string loginProvider, string name, CancellationToken cancellationToken) =>
        db.ExecuteNonQueryAsync(KbProcedures.UserToken.Remove,
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@LoginProvider", loginProvider, 128).NVarChar("@Name", name, 128),
            cancellationToken);

    public Task<string?> GetTokenAsync(BookerUser user, string loginProvider, string name, CancellationToken cancellationToken) =>
        db.QuerySingleAsync(KbProcedures.UserToken.Get, r => r.GetNullableString("Value"),
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@LoginProvider", loginProvider, 128).NVarChar("@Name", name, 128),
            cancellationToken);

    // ---- IUserRoleStore (platform roles only) --------------------------------------------

    public Task AddToRoleAsync(BookerUser user, string roleName, CancellationToken cancellationToken) =>
        db.ExecuteNonQueryAsync(KbProcedures.UserRole.Add,
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@NormalizedName", roleName, 256), cancellationToken);

    public Task RemoveFromRoleAsync(BookerUser user, string roleName, CancellationToken cancellationToken) =>
        db.ExecuteNonQueryAsync(KbProcedures.UserRole.Remove,
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id).NVarChar("@NormalizedName", roleName, 256), cancellationToken);

    public async Task<IList<string>> GetRolesAsync(BookerUser user, CancellationToken cancellationToken)
    {
        var roles = await db.QueryAsync(KbProcedures.UserRole.List, r => r.GetString("Name"),
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id), cancellationToken).ConfigureAwait(false);
        return roles.ToList();
    }

    public async Task<bool> IsInRoleAsync(BookerUser user, string roleName, CancellationToken cancellationToken)
    {
        var roles = await db.QueryAsync(KbProcedures.UserRole.List, r => r.GetString("NormalizedName"),
            new ParameterBuilder().BigInt("@UserId", NotNull(user).Id), cancellationToken).ConfigureAwait(false);
        return roles.Contains(roleName, StringComparer.Ordinal);
    }

    public async Task<IList<BookerUser>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken)
    {
        var users = await db.QueryAsync(KbProcedures.UserRole.ListUsersInRole, MapUser,
            new ParameterBuilder().NVarChar("@NormalizedName", roleName, 256), cancellationToken).ConfigureAwait(false);
        return users.ToList();
    }

    public void Dispose()
    {
        // Connections are owned by the scoped SqlSession, not the store.
    }

    internal static BookerUser MapUser(DbRecord r) => new()
    {
        Id = r.GetInt64("UserId"),
        PublicId = r.GetGuid("PublicId"),
        UserName = r.GetString("UserName"),
        NormalizedUserName = r.GetString("NormalizedUserName"),
        Email = r.GetNullableString("Email"),
        NormalizedEmail = r.GetNullableString("NormalizedEmail"),
        EmailConfirmed = r.GetBoolean("EmailConfirmed"),
        PasswordHash = r.GetNullableString("PasswordHash"),
        SecurityStamp = r.GetNullableString("SecurityStamp"),
        ConcurrencyStamp = r.GetString("ConcurrencyStamp"),
        PhoneNumber = r.GetNullableString("PhoneNumber"),
        PhoneNumberConfirmed = r.GetBoolean("PhoneNumberConfirmed"),
        TwoFactorEnabled = r.GetBoolean("TwoFactorEnabled"),
        LockoutEnd = r.GetNullableDateTimeOffset("LockoutEndUtc"),
        LockoutEnabled = r.GetBoolean("LockoutEnabled"),
        AccessFailedCount = r.GetInt32("AccessFailedCount"),
        DisplayName = r.GetString("DisplayName"),
        CreatedUtc = r.GetUtcDateTime("CreatedUtc"),
    };

    private static BookerUser NotNull(BookerUser user) => user ?? throw new ArgumentNullException(nameof(user));
}
