using Booker.Application.Abstractions;
using Booker.Web.Configuration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>The signed-in application area (/app).</summary>
[Authorize]
[RequireTenant]
public sealed class AppController(ITenantContext tenant, ConfigurationViewReader configuration, Booker.Application.Management.IOnboardingRepository onboarding) : Controller
{
    [HttpGet("/app")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) => View(new DashboardViewModel
    {
        Membership = tenant.Membership,
        UserDisplayName = User.FindFirst(BookerClaimTypes.DisplayName)?.Value ?? User.Identity?.Name ?? string.Empty,
        DiarySetup = await configuration.DiarySetupAsync(cancellationToken).ConfigureAwait(false),
        CanManageBusiness = tenant.HasPermission(Domain.Tenancy.Permissions.BusinessManage),
        Onboarding = await onboarding.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false),
    });
}
