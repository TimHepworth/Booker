using Booker.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Booker.Web.Tenancy;

/// <summary>
/// Requires an active, verified business membership. Without one, users are sent to choose or
/// create a business (or get 403 for JSON requests).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireTenantAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            return; // [Authorize] handles the challenge.
        }

        var tenant = context.HttpContext.RequestServices.GetRequiredService<ITenantContext>();
        if (tenant.HasTenant)
        {
            return;
        }

        context.Result = context.HttpContext.Request.Headers.Accept.Any(a => a?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true)
            ? new StatusCodeResult(StatusCodes.Status403Forbidden)
            : new RedirectToActionResult("Index", "Businesses", null);
    }
}
