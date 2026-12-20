using Booker.Application.Abstractions;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>The signed-in application area (/app).</summary>
[Authorize]
[RequireTenant]
public sealed class AppController(ITenantContext tenant) : Controller
{
    [HttpGet("/app")]
    public IActionResult Index() => View(new DashboardViewModel
    {
        Membership = tenant.Membership,
        UserDisplayName = User.FindFirst(BookerClaimTypes.DisplayName)?.Value ?? User.Identity?.Name ?? string.Empty,
    });
}
