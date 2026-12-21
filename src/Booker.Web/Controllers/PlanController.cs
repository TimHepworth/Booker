using Booker.Application.Abstractions;
using Booker.Application.Entitlements;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>The business's plan, what it includes and how much of each limit is used (spec §22). Requires Business.Manage.</summary>
[RequireTenant]
[RequirePermission(Permissions.BusinessManage)]
public sealed class PlanController(ITenantContext tenant, ISubscriptionEntitlementService entitlements, SubscriptionService subscriptions) : Controller
{
    [HttpGet("/app/plan")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var set = await entitlements.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var usage = await entitlements.GetUsageAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false);
        var plans = await subscriptions.ListPublicPlansAsync(cancellationToken).ConfigureAwait(false);
        return View(new PlanPageViewModel { Entitlements = set, Usage = usage, Plans = plans });
    }
}
