using System.Globalization;
using System.Security.Claims;
using Booker.Application.Preferences;
using Booker.Application.Tenancy;
using Booker.Domain.Identity;
using Booker.Web.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Adds Booker claims to the sign-in cookie: active business, language and theme preferences,
/// display name. Re-run by RefreshSignInAsync after a business switch or preference change.
/// </summary>
public sealed class BookerClaimsPrincipalFactory(
    UserManager<BookerUser> userManager,
    RoleManager<BookerRole> roleManager,
    IOptions<IdentityOptions> options,
    IUserPreferenceRepository preferences,
    BusinessSwitchService businesses)
    : UserClaimsPrincipalFactory<BookerUser, BookerRole>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(BookerUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);
        identity.AddClaim(new Claim(BookerClaimTypes.DisplayName, user.DisplayName));

        var prefs = await preferences.GetAsync(user.Id).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(prefs?.PreferredCulture))
        {
            identity.AddClaim(new Claim(BookerClaimTypes.Culture, prefs.PreferredCulture));
        }

        identity.AddClaim(new Claim(BookerClaimTypes.Theme, (prefs?.Theme ?? Domain.Preferences.ThemePreference.System).ToString()));

        var tenantId = await businesses.ChooseInitialTenantAsync(user.Id).ConfigureAwait(false);
        if (tenantId is not null)
        {
            identity.AddClaim(new Claim(BookerClaimTypes.TenantId, tenantId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        return identity;
    }
}
