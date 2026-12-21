using System.Text;
using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Tenancy;
using Booker.Web.Authorization;
using Booker.Web.Configuration;
using Booker.Web.Localization;
using Booker.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// Resources (rooms, bays, equipment...): types, capacity, availability and closures. Requires Resources.Manage and
/// is only offered when the business's template allocates resources (capability ResourceAllocation).
/// </summary>
[RequirePermission(Permissions.ResourcesManage)]
public sealed class ResourcesController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    IResourceRepository resources,
    ILocationRepository locations) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    [HttpGet("/app/resources")]
    public async Task<IActionResult> Index([FromQuery] bool inactive, CancellationToken cancellationToken)
    {
        if (!(await FeaturesAsync(cancellationToken).ConfigureAwait(false)).UsesResources)
        {
            return NotFound();
        }

        return View(new ResourceListModel
        {
            Resources = await resources.ListAsync(Tenant.TenantId, inactive, cancellationToken).ConfigureAwait(false),
            Types = await resources.ListTypesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
            ShowInactive = inactive,
        });
    }

    [HttpPost("/app/resources/types")]
    public async Task<IActionResult> CreateType([FromForm] string? name, [FromForm] int defaultCapacity, [FromForm] bool isPooled, CancellationToken cancellationToken)
    {
        if (!(await FeaturesAsync(cancellationToken).ConfigureAwait(false)).UsesResources)
        {
            return NotFound();
        }

        var key = TypeKey(name);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || key.Length == 0)
        {
            Toast("Error.TypeNameRequired");
            return Redirect("/app/resources#types");
        }

        try
        {
            await resources.CreateTypeAsync(Actor, key, name, isPooled, Math.Clamp(defaultCapacity, 1, 1000), cancellationToken).ConfigureAwait(false);
            Toast("ResourceTypes.Saved");
        }
        catch (DuplicateKeyException)
        {
            Toast("Error.TypeDuplicate");
        }

        return Redirect("/app/resources#types");
    }

    [HttpGet("/app/resources/new")]
    public async Task<IActionResult> New([FromQuery] int? type, CancellationToken cancellationToken)
    {
        if (!(await FeaturesAsync(cancellationToken).ConfigureAwait(false)).UsesResources)
        {
            return NotFound();
        }

        var page = await PageAsync(new ResourceForm(), null, cancellationToken).ConfigureAwait(false);
        var chosen = page.Types.FirstOrDefault(t => t.ResourceTypeId == type) ?? (page.Types.Count == 1 ? page.Types[0] : null);
        page.Form.ResourceTypeId = chosen?.ResourceTypeId;
        page.Form.Capacity = chosen?.DefaultCapacity ?? 1;
        page.Form.LocationId = page.Locations.Count == 1 ? page.Locations[0].LocationId : null;
        return View("Edit", page);
    }

    [HttpPost("/app/resources/new")]
    public Task<IActionResult> Create(ResourcePageModel model, CancellationToken cancellationToken) => SaveAsync(null, model, cancellationToken);

    [HttpGet("/app/resources/{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var details = await resources.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        var r = details.Resource;
        return View(await PageAsync(new ResourceForm
        {
            ResourceId = r.ResourceId,
            RowVersion = RowVersionText(r.RowVersion),
            Name = r.Name,
            ResourceTypeId = r.ResourceTypeId,
            LocationId = r.LocationId,
            Capacity = r.Capacity,
            ColourKey = r.ColourKey,
            IsBookable = r.IsBookable,
            IsActive = r.IsActive,
            SortOrder = r.SortOrder,
            Fields = await FieldValuesAsync(FieldEntity.Resource, r.ResourceId, cancellationToken).ConfigureAwait(false),
        }, details, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("/app/resources/{id:int}")]
    public Task<IActionResult> Update(int id, ResourcePageModel model, CancellationToken cancellationToken) => SaveAsync(id, model, cancellationToken);

    [HttpPost("/app/resources/{id:int}/closures")]
    public async Task<IActionResult> AddClosure(int id, ClosureForm closure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(closure);
        var timeZone = await TimeZoneForAsync(id, cancellationToken).ConfigureAwait(false);
        var range = ModelState.IsValid ? ToUtcRange(closure.StartDate, closure.StartTime, closure.EndDate, closure.EndTime, timeZone) : null;
        if (range is not { } utc)
        {
            Toast("Error.DateRangeInvalid");
            return Redirect($"/app/resources/{id}#closures");
        }

        await resources.AddClosureAsync(Actor, id, utc.StartUtc, utc.EndUtc, closure.Reason, cancellationToken).ConfigureAwait(false);
        Toast("Closures.Added");
        return Redirect($"/app/resources/{id}#closures");
    }

    [HttpPost("/app/resources/{id:int}/closures/{closureId:long}/remove")]
    public async Task<IActionResult> RemoveClosure(int id, long closureId, CancellationToken cancellationToken)
    {
        await resources.RemoveClosureAsync(Actor, closureId, cancellationToken).ConfigureAwait(false);
        Toast("Closures.Removed");
        return Redirect($"/app/resources/{id}#closures");
    }

    private async Task<IActionResult> SaveAsync(int? id, ResourcePageModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!(await FeaturesAsync(cancellationToken).ConfigureAwait(false)).UsesResources)
        {
            return NotFound();
        }

        var form = model.Form;
        byte[]? rowVersion = null;
        if (id is not null && (rowVersion = ParseRowVersion(form.RowVersion)) is null)
        {
            return BadRequest();
        }

        var definitions = await FieldDefinitionsAsync(FieldEntity.Resource, cancellationToken).ConfigureAwait(false);
        var fieldValues = ReadFields(definitions, form.Fields);
        if (!ManagementFeatures.IsColour(form.ColourKey))
        {
            AddError("ColourInvalid");
        }

        var (intervals, complete) = model.Availability.ToIntervals(allowBreaks: false);
        if (!complete)
        {
            AddError("HoursIncomplete");
        }

        foreach (var error in ManagementFeatures.ValidateWeek(intervals.ToList(), allowBreaks: false))
        {
            AddError(error.Replace(".", string.Empty, StringComparison.Ordinal));
        }

        if (ModelState.IsValid && form.ResourceTypeId is { } typeId)
        {
            var input = new ResourceInput(typeId, form.LocationId, form.Name, form.Capacity, form.ColourKey, form.IsBookable, form.SortOrder, form.IsActive);
            try
            {
                var resourceId = await InTransactionAsync(async () =>
                {
                    var savedId = id ?? await resources.CreateAsync(Actor, input, cancellationToken).ConfigureAwait(false);
                    if (id is not null)
                    {
                        await resources.UpdateAsync(Actor, savedId, rowVersion!, input, cancellationToken).ConfigureAwait(false);
                    }

                    await resources.ReplaceAvailabilityAsync(Actor, savedId, intervals.ToList(), cancellationToken).ConfigureAwait(false);
                    await SaveFieldsAsync(savedId, fieldValues, cancellationToken).ConfigureAwait(false);
                    return savedId;
                }, cancellationToken).ConfigureAwait(false);
                Toast("Resources.Saved");
                return Redirect($"/app/resources/{resourceId}");
            }
            catch (BookerException ex) when (TryHandle(ex))
            {
            }
        }

        ResourceDetails? details = null;
        if (id is not null && (details = await resources.GetAsync(Tenant.TenantId, id.Value, cancellationToken).ConfigureAwait(false)) is null)
        {
            return NotFound();
        }

        form.ResourceId = id;
        var page = await PageAsync(form, details, cancellationToken).ConfigureAwait(false);
        page.Availability = model.Availability;
        return View("Edit", page);
    }

    private async Task<ResourcePageModel> PageAsync(ResourceForm form, ResourceDetails? details, CancellationToken cancellationToken)
    {
        var allLocations = await locations.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new ResourcePageModel
        {
            Form = form,
            Availability = WeekInput.From(details?.Availability ?? []),
            Closures = details?.UpcomingClosures ?? [],
            Types = [.. (await resources.ListTypesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).Where(t => t.IsActive || t.ResourceTypeId == form.ResourceTypeId)],
            Locations = allLocations,
            FieldDefinitions = await FieldDefinitionsAsync(FieldEntity.Resource, cancellationToken).ConfigureAwait(false),
            TimeZoneId = allLocations.FirstOrDefault(l => l.LocationId == form.LocationId)?.TimeZoneId ?? Tenant.Membership.TimeZoneId,
        };
    }

    /// <summary>Closures are entered in the resource's location time, or the business's when it has no location.</summary>
    private async Task<string> TimeZoneForAsync(int resourceId, CancellationToken cancellationToken)
    {
        var details = await resources.GetAsync(Tenant.TenantId, resourceId, cancellationToken).ConfigureAwait(false);
        if (details?.Resource.LocationId is { } locationId
            && await locations.GetAsync(Tenant.TenantId, locationId, cancellationToken).ConfigureAwait(false) is { } location)
        {
            return location.Location.TimeZoneId;
        }

        return Tenant.Membership.TimeZoneId;
    }

    /// <summary>A stable key from a business's own type name: letters and digits only, at most 50 characters.</summary>
    private static string TypeKey(string? name)
    {
        var builder = new StringBuilder();
        foreach (var c in (name ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(builder.Length == 0 ? char.ToUpperInvariant(c) : c);
            }
        }

        var key = builder.ToString();
        return key.Length > 40 ? key[..40] : key;
    }
}
