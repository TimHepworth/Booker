using Booker.Application.Administration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// Subscription plans, entitlements and prices, and SMS credit pricing (spec §21, §25, §32): all data, changed here
/// without code changes. Prices are Stripe prices created in the Stripe dashboard first; nothing here charges anyone.
/// </summary>
public sealed class AdminPricingController(AdministrationService administration, IStringLocalizer<SharedResource> localizer)
    : AdminControllerBase(administration, localizer)
{
    [HttpGet("/admin/plans")]
    public async Task<IActionResult> Plans(CancellationToken cancellationToken) =>
        View("~/Views/Admin/Plans.cshtml", await Administration.GetPlansAsync(cancellationToken).ConfigureAwait(false));

    [HttpPost("/admin/plans/{code}")]
    public Task<IActionResult> UpdatePlan(string code, [FromForm] short sortOrder, [FromForm] bool isPublic, [FromForm] bool isRecommended,
        [FromForm] bool isDefault, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.UpdatePlanAsync(AdminUserId, new PlanSettings(code, sortOrder, isPublic, isRecommended, isDefault), cancellationToken),
            "Admin.Saved", "/admin/plans");

    [HttpPost("/admin/plans/{code}/features/{featureKey}")]
    public Task<IActionResult> SaveFeature(string code, string featureKey, [FromForm] string? enabled, [FromForm] int? limit,
        [FromForm] bool unlimited, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.SavePlanFeatureAsync(AdminUserId,
                new PlanFeatureValue(code, featureKey, enabled is null ? null : enabled == "true", enabled is not null || unlimited ? null : limit ?? 0),
                cancellationToken),
            "Admin.Plans.FeatureSaved", "/admin/plans#kb-entitlements");

    [HttpPost("/admin/plans/prices")]
    public Task<IActionResult> AddPlanPrice([FromForm] AdminPriceForm form, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.AddPlanPriceAsync(AdminUserId,
                new NewPlanPrice(form.Plan ?? string.Empty, form.Currency ?? string.Empty, form.Interval ?? string.Empty, form.Amount ?? -1, form.StripePriceId ?? string.Empty, form.StripeProductId),
                cancellationToken),
            "Admin.Plans.PriceAdded", "/admin/plans#kb-prices");

    [HttpGet("/admin/sms-pricing")]
    public async Task<IActionResult> SmsPricing(CancellationToken cancellationToken) =>
        View("~/Views/Admin/SmsPricing.cshtml", new AdminSmsPricingViewModel
        {
            Catalog = await Administration.GetSmsPackagesAsync(cancellationToken).ConfigureAwait(false),
            Usage = await Administration.ListSmsUsageAsync(cancellationToken: cancellationToken).ConfigureAwait(false),
            UsageSinceUtc = Administration.StatisticsSince(),
        });

    [HttpPost("/admin/sms-pricing/packages")]
    public Task<IActionResult> SavePackage([FromForm] string code, [FromForm] int credits, [FromForm] short sortOrder, [FromForm] bool isVisible,
        [FromForm] bool isAvailable, [FromForm] bool isRecommended, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.SaveSmsPackageAsync(AdminUserId,
                new SmsPackageSettings(code ?? string.Empty, credits, sortOrder, isVisible, isAvailable, isRecommended), cancellationToken),
            "Admin.Saved", "/admin/sms-pricing");

    [HttpPost("/admin/sms-pricing/prices")]
    public Task<IActionResult> AddPackagePrice([FromForm] AdminPriceForm form, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.AddSmsPackagePriceAsync(AdminUserId,
                new NewSmsPackagePrice(form.Package ?? string.Empty, form.Currency ?? string.Empty, form.Amount ?? -1, form.StripePriceId ?? string.Empty, form.StripeProductId),
                cancellationToken),
            "Admin.Plans.PriceAdded", "/admin/sms-pricing");
}
