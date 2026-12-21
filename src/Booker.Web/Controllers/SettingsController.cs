using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Web.Configuration;
using Booker.Application.Tenancy;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Booker.Web.Controllers;

/// <summary>Business settings for the active business. Requires Business.Manage.</summary>
[RequireTenant]
[RequirePermission(Permissions.BusinessManage)]
public sealed class SettingsController(
    ITenantContext tenant,
    ITenantRepository tenants,
    IOptions<TenancyOptions> tenancyOptions,
    IMemoryCache cache,
    TenantConfigurationService configurationService,
    ConfigurationViewReader configurationView,
    CurrentConfiguration currentConfiguration,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/app/settings")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var current = await tenants.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false)
                      ?? throw new NotFoundException();
        var model = new BusinessSettingsViewModel
        {
            DisplayName = current.DisplayName,
            TimeZoneId = current.TimeZoneId,
            DefaultCulture = current.DefaultCulture,
            CurrencyCode = current.CurrencyCode,
            RowVersion = Convert.ToBase64String(current.RowVersion),
            Slug = current.Slug,
        };
        await AddIndustryChoicesAsync(model, cancellationToken).ConfigureAwait(false);
        return View(model);
    }

    [HttpPost("/app/settings/industry")]
    public async Task<IActionResult> Industry([FromForm] short industryId, CancellationToken cancellationToken)
    {
        try
        {
            // The tenant and actor come from the verified server-side context, never from the form.
            await configurationService.ApplyIndustryAsync(tenant.TenantId, tenant.UserId, industryId, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainValidationException ex) when (ex.ReasonCode == "IndustryNotAvailable")
        {
            TempData["Toast"] = localizer["Error.IndustryNotAvailable"].Value;
            return RedirectToAction(nameof(Index));
        }

        TempData["Toast"] = localizer["Settings.Industry.Saved"].Value;
        return RedirectToAction(nameof(Index));
    }

    private async Task AddIndustryChoicesAsync(BusinessSettingsViewModel model, CancellationToken cancellationToken)
    {
        model.IndustryGroups = await configurationView.IndustryGroupsAsync(cancellationToken).ConfigureAwait(false);
        var setup = await configurationView.DiarySetupAsync(cancellationToken).ConfigureAwait(false);
        model.CurrentIndustryName = setup?.IndustryName;
        model.CurrentIndustryId = (await currentConfiguration.GetAsync(cancellationToken).ConfigureAwait(false))?.IndustryId;
    }

    [HttpPost("/app/settings")]
    public async Task<IActionResult> Index(BusinessSettingsViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!TimeZoneChoices.All.Contains(model.TimeZoneId))
        {
            ModelState.AddModelError(nameof(model.TimeZoneId), localizer["Error.TimeZoneInvalid"]);
        }

        if (!Currencies.IsSupported(model.CurrencyCode))
        {
            ModelState.AddModelError(nameof(model.CurrencyCode), localizer["Error.CurrencyNotSupported"]);
        }

        if (!tenancyOptions.Value.SupportedCultures.Contains(model.DefaultCulture))
        {
            ModelState.AddModelError(nameof(model.DefaultCulture), localizer["Error.CultureNotSupported"]);
        }

        if (!ModelState.IsValid)
        {
            await AddIndustryChoicesAsync(model, cancellationToken).ConfigureAwait(false);
            return View(model);
        }

        byte[] rowVersion;
        try
        {
            rowVersion = Convert.FromBase64String(model.RowVersion);
        }
        catch (FormatException)
        {
            return BadRequest();
        }

        try
        {
            // The tenant id comes from the verified server-side context, never from the form.
            await tenants.UpdateAsync(
                tenant.TenantId,
                tenant.UserId,
                new TenantDetails(model.DisplayName.Trim(), model.TimeZoneId, model.DefaultCulture, model.CurrencyCode),
                rowVersion,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            ModelState.AddModelError(string.Empty, localizer["Error.ConcurrencyConflict"]);
            await AddIndustryChoicesAsync(model, cancellationToken).ConfigureAwait(false);
            return View(model);
        }

        TenantContextMiddleware.Evict(cache, tenant.Membership);
        TempData["Toast"] = localizer["Settings.Saved"].Value;
        return RedirectToAction(nameof(Index));
    }
}
