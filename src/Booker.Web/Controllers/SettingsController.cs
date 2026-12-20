using Booker.Application.Abstractions;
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
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("/app/settings")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var current = await tenants.GetAsync(tenant.TenantId, cancellationToken).ConfigureAwait(false)
                      ?? throw new NotFoundException();
        return View(new BusinessSettingsViewModel
        {
            DisplayName = current.DisplayName,
            TimeZoneId = current.TimeZoneId,
            DefaultCulture = current.DefaultCulture,
            CurrencyCode = current.CurrencyCode,
            RowVersion = Convert.ToBase64String(current.RowVersion),
            Slug = current.Slug,
        });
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
            return View(model);
        }

        TenantContextMiddleware.Evict(cache, tenant.Membership);
        TempData["Toast"] = localizer["Settings.Saved"].Value;
        return RedirectToAction(nameof(Index));
    }
}
