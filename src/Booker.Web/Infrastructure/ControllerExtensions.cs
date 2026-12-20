using System.Globalization;
using System.Security.Claims;

namespace Booker.Web.Infrastructure;

public static class ClaimsPrincipalExtensions
{
    public static long GetUserId(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var value = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? throw new InvalidOperationException("The user is not signed in.");
        return long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
