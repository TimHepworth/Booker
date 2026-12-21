using Booker.Application.Administration;
using Booker.Application.Entitlements;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>Platform overview and businesses (spec §32).</summary>
public sealed class AdminController(
    AdministrationService administration,
    ISubscriptionEntitlementService entitlements,
    IStringLocalizer<SharedResource> localizer) : AdminControllerBase(administration, localizer)
{
    [HttpGet("/admin")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await Administration.GetStatisticsAsync(cancellationToken: cancellationToken).ConfigureAwait(false));

    [HttpGet("/admin/businesses")]
    public async Task<IActionResult> Businesses([FromQuery] string? q, CancellationToken cancellationToken)
    {
        ViewData["Search"] = q;
        return View(await Administration.ListBusinessesAsync(q, cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("/admin/businesses/{id:int}")]
    public async Task<IActionResult> Business(int id, CancellationToken cancellationToken)
    {
        var business = await Administration.GetBusinessAsync(id, cancellationToken).ConfigureAwait(false);
        if (business is null)
        {
            return NotFound();
        }

        return View(new AdminBusinessViewModel
        {
            Business = business,
            Entitlements = await entitlements.GetAsync(id, cancellationToken).ConfigureAwait(false),
            Usage = await entitlements.GetUsageAsync(id, cancellationToken).ConfigureAwait(false),
            Plans = await Administration.GetPlansAsync(cancellationToken).ConfigureAwait(false),
            Audit = await Administration.ListAuditAsync(new AuditQuery(TenantId: id, Take: 20), cancellationToken).ConfigureAwait(false),
            RequestKey = Guid.NewGuid().ToString("N"),
        });
    }

    [HttpPost("/admin/businesses/{id:int}/overrides")]
    public Task<IActionResult> SaveOverride(int id, [FromForm] string featureKey, [FromForm] string? enabled, [FromForm] int? limit,
        [FromForm] string? reason, [FromForm] DateTime? expires, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.SaveOverrideAsync(AdminUserId, id, featureKey ?? string.Empty,
                enabled is null ? null : enabled == "true", enabled is null ? limit : null, reason,
                expires is { } e ? DateTime.SpecifyKind(e.Date, DateTimeKind.Utc) : null, cancellationToken),
            "Admin.Saved", $"/admin/businesses/{id}");

    [HttpPost("/admin/businesses/{id:int}/overrides/remove")]
    public Task<IActionResult> RemoveOverride(int id, [FromForm] string featureKey, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.RemoveOverrideAsync(AdminUserId, id, featureKey ?? string.Empty, cancellationToken),
            "Admin.Saved", $"/admin/businesses/{id}");

    [HttpPost("/admin/businesses/{id:int}/sms-adjust")]
    public Task<IActionResult> AdjustSms(int id, [FromForm] int credits, [FromForm] string? reason, [FromForm] string? requestKey, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.AdjustSmsCreditsAsync(AdminUserId, id, credits, reason, requestKey, cancellationToken),
            "Admin.Business.Adjusted", $"/admin/businesses/{id}");
}
