using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Configuration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>Staff: directory, working hours and breaks, time off, services, locations, colours and user links. Requires Staff.Manage.</summary>
[RequirePermission(Permissions.StaffManage)]
public sealed class StaffController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    IStaffRepository staff,
    IServiceRepository services,
    ILocationRepository locations,
    ITenantMembershipRepository members) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    [HttpGet("/app/staff")]
    public async Task<IActionResult> Index([FromQuery] bool inactive, CancellationToken cancellationToken)
    {
        ViewData["ShowInactive"] = inactive;
        return View(await staff.ListAsync(Tenant.TenantId, inactive, cancellationToken).ConfigureAwait(false));
    }

    [HttpGet("/app/staff/new")]
    public async Task<IActionResult> New(CancellationToken cancellationToken)
    {
        var page = await PageAsync(new StaffForm(), null, cancellationToken).ConfigureAwait(false);
        page.Hours = WeekInput.From(ManagementFeatures.DefaultWeek());
        page.ServiceIds = [.. page.Services.Select(s => s.ServiceId)];
        page.LocationIds = page.Locations.Count == 1 ? [page.Locations[0].LocationId] : [];
        return View("Edit", page);
    }

    [HttpPost("/app/staff/new")]
    public Task<IActionResult> Create(StaffPageModel model, [FromForm] List<int>? serviceIds, [FromForm] List<int>? locationIds, CancellationToken cancellationToken) =>
        SaveAsync(null, model, serviceIds ?? [], locationIds ?? [], cancellationToken);

    [HttpGet("/app/staff/{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var details = await staff.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        var s = details.Staff;
        var page = await PageAsync(new StaffForm
        {
            StaffId = s.StaffId,
            RowVersion = RowVersionText(s.RowVersion),
            DisplayName = s.DisplayName,
            Email = s.Email,
            Phone = s.Phone,
            ColourKey = s.ColourKey,
            IsBookable = s.IsBookable,
            IsActive = s.IsActive,
            SortOrder = s.SortOrder,
            UserId = s.UserId,
            Fields = await FieldValuesAsync(FieldEntity.Staff, s.StaffId, cancellationToken).ConfigureAwait(false),
        }, details, cancellationToken).ConfigureAwait(false);
        return View(page);
    }

    [HttpPost("/app/staff/{id:int}")]
    public Task<IActionResult> Update(int id, StaffPageModel model, [FromForm] List<int>? serviceIds, [FromForm] List<int>? locationIds, CancellationToken cancellationToken) =>
        SaveAsync(id, model, serviceIds ?? [], locationIds ?? [], cancellationToken);

    [HttpPost("/app/staff/{id:int}/time-off")]
    public async Task<IActionResult> AddTimeOff(int id, [Bind(Prefix = "NewTimeOff")] TimeOffForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var range = ModelState.IsValid
            ? ToUtcRange(form.StartDate, form.StartTime, form.EndDate, form.EndTime, Tenant.Membership.TimeZoneId)
            : null;
        if (range is not { } utc || !Enum.IsDefined(form.Kind))
        {
            Toast("Error.DateRangeInvalid");
            return Redirect($"/app/staff/{id}#time-off");
        }

        await staff.AddTimeOffAsync(Actor, id, utc.StartUtc, utc.EndUtc, form.Kind, form.Note, cancellationToken).ConfigureAwait(false);
        Toast("TimeOff.Added");
        return Redirect($"/app/staff/{id}#time-off");
    }

    [HttpPost("/app/staff/{id:int}/time-off/{timeOffId:long}/remove")]
    public async Task<IActionResult> RemoveTimeOff(int id, long timeOffId, CancellationToken cancellationToken)
    {
        await staff.RemoveTimeOffAsync(Actor, timeOffId, cancellationToken).ConfigureAwait(false);
        Toast("TimeOff.Removed");
        return Redirect($"/app/staff/{id}#time-off");
    }

    private async Task<IActionResult> SaveAsync(int? id, StaffPageModel model, List<int> serviceIds, List<int> locationIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var form = model.Form;
        byte[]? rowVersion = null;
        if (id is not null && (rowVersion = ParseRowVersion(form.RowVersion)) is null)
        {
            return BadRequest();
        }

        var definitions = await FieldDefinitionsAsync(FieldEntity.Staff, cancellationToken).ConfigureAwait(false);
        var fieldValues = ReadFields(definitions, form.Fields);
        if (!ManagementFeatures.IsColour(form.ColourKey))
        {
            AddError("ColourInvalid");
        }

        var (intervals, complete) = model.Hours.ToIntervals(allowBreaks: true);
        if (!complete)
        {
            AddError("HoursIncomplete");
        }

        foreach (var error in ManagementFeatures.ValidateWeek(intervals.ToList(), allowBreaks: true))
        {
            AddError(error.Replace(".", string.Empty, StringComparison.Ordinal));
        }

        if (form.UserId is { } userId && !(await members.ListMembersAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).Any(m => m.UserId == userId))
        {
            AddError("UserNotMember");
        }

        if (ModelState.IsValid)
        {
            var input = new StaffInput(form.DisplayName, form.Email, form.Phone, form.ColourKey, form.IsBookable, form.SortOrder, form.UserId, form.IsActive);
            try
            {
                var staffId = await InTransactionAsync(async () =>
                {
                    var savedId = id ?? await staff.CreateAsync(Actor, input, cancellationToken).ConfigureAwait(false);
                    if (id is not null)
                    {
                        await staff.UpdateAsync(Actor, savedId, rowVersion!, input, cancellationToken).ConfigureAwait(false);
                    }

                    await staff.ReplaceAvailabilityAsync(Actor, savedId, intervals.ToList(), cancellationToken).ConfigureAwait(false);
                    await staff.ReplaceServicesAsync(Actor, savedId, serviceIds, cancellationToken).ConfigureAwait(false);
                    await staff.ReplaceLocationsAsync(Actor, savedId, locationIds, cancellationToken).ConfigureAwait(false);
                    await SaveFieldsAsync(savedId, fieldValues, cancellationToken).ConfigureAwait(false);
                    return savedId;
                }, cancellationToken).ConfigureAwait(false);
                Toast("Staff.Saved");
                return Redirect($"/app/staff/{staffId}");
            }
            catch (BookerException ex) when (TryHandle(ex))
            {
            }
        }

        StaffDetails? details = null;
        if (id is not null && (details = await staff.GetAsync(Tenant.TenantId, id.Value, cancellationToken).ConfigureAwait(false)) is null)
        {
            return NotFound();
        }

        form.StaffId = id;
        var page = await PageAsync(form, details, cancellationToken).ConfigureAwait(false);
        page.Hours = model.Hours;
        page.ServiceIds = serviceIds;
        page.LocationIds = locationIds;
        return View("Edit", page);
    }

    private async Task<StaffPageModel> PageAsync(StaffForm form, StaffDetails? details, CancellationToken cancellationToken) => new()
    {
        Form = form,
        Hours = WeekInput.From(details?.Availability ?? []),
        TimeOff = details?.UpcomingTimeOff ?? [],
        TimeZoneId = Tenant.Membership.TimeZoneId,
        Services = await services.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false),
        ServiceIds = details?.ServiceIds ?? [],
        Locations = await locations.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false),
        LocationIds = details?.LocationIds ?? [],
        Users = [.. (await members.ListMembersAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).Select(m => new UserChoice(m.UserId, m.DisplayName))],
        FieldDefinitions = await FieldDefinitionsAsync(FieldEntity.Staff, cancellationToken).ConfigureAwait(false),
    };
}
