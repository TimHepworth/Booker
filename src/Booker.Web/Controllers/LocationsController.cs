using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Configuration;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>Locations: addresses, time zones, opening hours and closures. Requires Business.Manage.</summary>
[RequirePermission(Permissions.BusinessManage)]
public sealed class LocationsController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    ILocationRepository locations) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    [HttpGet("/app/locations")]
    public async Task<IActionResult> Index([FromQuery] bool inactive, CancellationToken cancellationToken)
    {
        ViewData["ShowInactive"] = inactive;
        return View(await locations.ListAsync(Tenant.TenantId, inactive, cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("/app/locations/new")]
    public IActionResult New() => View("Edit", new LocationPageModel
    {
        Form = new LocationForm { TimeZoneId = Tenant.Membership.TimeZoneId },
        Hours = WeekInput.From(ManagementFeatures.DefaultWeek()),
    });

    [HttpPost("/app/locations/new")]
    public async Task<IActionResult> Create(LocationPageModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var (hours, _) = Validate(model);
        if (!ModelState.IsValid)
        {
            return View("Edit", model);
        }

        try
        {
            var id = await InTransactionAsync(async () =>
            {
                var created = await locations.CreateAsync(Actor, ToInput(model.Form), cancellationToken).ConfigureAwait(false);
                await locations.ReplaceOpeningHoursAsync(Actor, created, hours, cancellationToken).ConfigureAwait(false);
                return created;
            }, cancellationToken).ConfigureAwait(false);
            Toast("Locations.Saved");
            return Redirect($"/app/locations/{id}");
        }
        catch (BookerException ex) when (TryHandle(ex))
        {
            return View("Edit", model);
        }
    }

    [HttpGet("/app/locations/{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var details = await locations.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        return details is null ? NotFound() : View(ToPage(details));
    }

    [HttpPost("/app/locations/{id:int}")]
    public async Task<IActionResult> Update(int id, LocationPageModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var rowVersion = ParseRowVersion(model.Form.RowVersion);
        if (rowVersion is null)
        {
            return BadRequest();
        }

        var (hours, _) = Validate(model);
        if (ModelState.IsValid)
        {
            try
            {
                await InTransactionAsync(async () =>
                {
                    await locations.UpdateAsync(Actor, id, rowVersion, ToInput(model.Form), cancellationToken).ConfigureAwait(false);
                    await locations.ReplaceOpeningHoursAsync(Actor, id, hours, cancellationToken).ConfigureAwait(false);
                    return id;
                }, cancellationToken).ConfigureAwait(false);
                Toast("Locations.Saved");
                return Redirect($"/app/locations/{id}");
            }
            catch (BookerException ex) when (TryHandle(ex))
            {
            }
        }

        var details = await locations.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        model.Form.LocationId = id;
        model.Closures = details.Closures;
        return View("Edit", model);
    }

    [HttpPost("/app/locations/{id:int}/closures")]
    public async Task<IActionResult> AddClosure(int id, ClosureForm closure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(closure);
        if (!ModelState.IsValid || closure.StartDate is not { } start || closure.EndDate is not { } end || end < start)
        {
            Toast("Error.DateRangeInvalid");
            return Redirect($"/app/locations/{id}#closures");
        }

        await locations.AddClosureAsync(Actor, id, start, end, closure.Reason, cancellationToken).ConfigureAwait(false);
        Toast("Closures.Added");
        return Redirect($"/app/locations/{id}#closures");
    }

    [HttpPost("/app/locations/{id:int}/closures/{closureId:long}/remove")]
    public async Task<IActionResult> RemoveClosure(int id, long closureId, CancellationToken cancellationToken)
    {
        await locations.RemoveClosureAsync(Actor, closureId, cancellationToken).ConfigureAwait(false);
        Toast("Closures.Removed");
        return Redirect($"/app/locations/{id}#closures");
    }

    private (IReadOnlyList<WeeklyInterval> Hours, bool Complete) Validate(LocationPageModel model)
    {
        if (!TimeZoneChoices.All.Contains(model.Form.TimeZoneId))
        {
            ModelState.AddModelError("Form.TimeZoneId", L["Error.TimeZoneInvalid"]);
        }

        var (hours, complete) = model.Hours.ToIntervals(allowBreaks: false);
        if (!complete)
        {
            AddError("HoursIncomplete");
        }

        foreach (var error in ManagementFeatures.ValidateWeek(hours.ToList(), allowBreaks: false))
        {
            AddError(error.Replace(".", string.Empty, StringComparison.Ordinal));
        }

        return (hours, complete);
    }

    private static LocationInput ToInput(LocationForm form) =>
        new(form.Name, form.TimeZoneId, form.Phone, form.SortOrder, form.Address.ToAddress(), form.IsActive);

    private static LocationPageModel ToPage(LocationDetails details) => new()
    {
        Form = new LocationForm
        {
            LocationId = details.Location.LocationId,
            RowVersion = RowVersionText(details.Location.RowVersion),
            Name = details.Location.Name,
            TimeZoneId = details.Location.TimeZoneId,
            Phone = details.Location.Phone,
            Address = AddressInput.From(details.Location.Address),
            IsActive = details.Location.IsActive,
            SortOrder = details.Location.SortOrder,
        },
        Hours = WeekInput.From(details.OpeningHours),
        Closures = details.Closures,
    };
}
