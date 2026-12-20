using Booker.Application.Preferences;
using Booker.Application.Tenancy;
using Booker.Domain.Identity;
using Booker.Domain.Preferences;
using Booker.Web.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Booker.Web.Controllers;

/// <summary>Language and theme selection for everyone; saved per user when signed in (spec §19, §20).</summary>
public sealed class PreferencesController(
    IUserPreferenceRepository preferences,
    IOptions<TenancyOptions> tenancyOptions,
    UserManager<BookerUser> users,
    SignInManager<BookerUser> signIn) : Controller
{
    [HttpPost("/preferences/culture")]
    public async Task<IActionResult> Culture(string culture, string? returnUrl, CancellationToken cancellationToken)
    {
        if (!tenancyOptions.Value.SupportedCultures.Contains(culture))
        {
            return BadRequest();
        }

        Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, Secure = Request.IsHttps, HttpOnly = true, SameSite = SameSiteMode.Lax });

        if (User.Identity?.IsAuthenticated == true)
        {
            await preferences.SetAsync(User.GetUserId(), culture, theme: null, lastTenantId: null, cancellationToken).ConfigureAwait(false);
            await RefreshAsync().ConfigureAwait(false);
        }

        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }

    /// <summary>Called by theme.js. Anonymous visitors keep their choice in localStorage only.</summary>
    [HttpPost("/preferences/theme")]
    public async Task<IActionResult> Theme(string theme, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<ThemePreference>(theme, ignoreCase: false, out var parsed) || !Enum.IsDefined(parsed))
        {
            return BadRequest();
        }

        if (User.Identity?.IsAuthenticated == true)
        {
            await preferences.SetAsync(User.GetUserId(), culture: null, parsed, lastTenantId: null, cancellationToken).ConfigureAwait(false);
            await RefreshAsync().ConfigureAwait(false);
        }

        return NoContent();
    }

    private async Task RefreshAsync()
    {
        var user = await users.GetUserAsync(User).ConfigureAwait(false);
        if (user is not null)
        {
            await signIn.RefreshSignInAsync(user).ConfigureAwait(false);
        }
    }
}
