using Microsoft.AspNetCore.Localization;

namespace Booker.Web.Localization;

/// <summary>Uses the signed-in user's saved language (spec §20). Falls through to the cookie, then Accept-Language.</summary>
public sealed class UserPreferenceRequestCultureProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var culture = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst(BookerClaimTypes.Culture)?.Value
            : null;

        return Task.FromResult(string.IsNullOrEmpty(culture) ? null : new ProviderCultureResult(culture));
    }
}
