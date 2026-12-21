using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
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
/// Set-up screens for the Phase 6 capabilities: session packages, service areas, terms and seasons, and resource
/// combinations. Each screen exists only while its capability is on for the business (otherwise 404), and needs the
/// permission of the thing it configures. Every change goes through a stored procedure that checks the tenant again.
/// </summary>
public sealed class BookingSetupController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    IBookingConfigurationProvider bookingConfiguration,
    PackageService packages,
    IServiceRepository services,
    IStaffRepository staff,
    IResourceRepository resources,
    IServiceAreaRepository areas,
    ISchedulePeriodRepository periods,
    IResourceCombinationRepository combinations) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    private Task<BookingConfiguration> EngineAsync(CancellationToken cancellationToken) => bookingConfiguration.GetAsync(Tenant.TenantId, cancellationToken);

    // ------------------------------------------------------------------ Packages

    [HttpGet("/app/packages")]
    [RequirePermission(Permissions.ServicesManage)]
    public async Task<IActionResult> Packages(CancellationToken cancellationToken)
    {
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).SessionPackages)
        {
            return NotFound();
        }

        return View(new PackagesPageModel
        {
            Packages = await packages.ListPackagesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
            Services = await services.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false),
        });
    }

    [HttpPost("/app/packages")]
    [RequirePermission(Permissions.ServicesManage)]
    public async Task<IActionResult> SavePackage(PackageForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).SessionPackages)
        {
            return NotFound();
        }

        return await SaveAsync("/app/packages", form.Id, form.RowVersion, async rowVersion =>
        {
            if (string.IsNullOrWhiteSpace(form.Name) || form.ServiceId is not { } serviceId || form.SessionCount is not { } count || form.Price is not { } price)
            {
                throw new DomainValidationException("Packages.Invalid");
            }

            return await packages.SavePackageAsync(Actor, form.Id, rowVersion,
                new ServicePackageInput(form.Name.Trim(), serviceId, count, price, form.ValidityDays, form.IsActive), cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    [HttpPost("/app/customers/{customerId:long}/packages")]
    [RequirePermission(Permissions.CustomersManage)]
    public async Task<IActionResult> SellPackage(long customerId, [FromForm] int? servicePackageId, CancellationToken cancellationToken)
    {
        var target = $"/app/customers/{customerId}#packages";
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).SessionPackages)
        {
            return NotFound();
        }

        try
        {
            await packages.SellAsync(Tenant.TenantId, Tenant.UserId, customerId,
                servicePackageId ?? throw new DomainValidationException("Packages.NotFound"), cancellationToken).ConfigureAwait(false);
            Toast("Packages.Sold");
        }
        catch (DomainValidationException ex)
        {
            Toast("Error." + ex.ReasonCode);
        }

        return Redirect(target);
    }

    // ------------------------------------------------------------------ Service areas

    [HttpGet("/app/service-areas")]
    [RequirePermission(Permissions.StaffManage)]
    public async Task<IActionResult> ServiceAreas(CancellationToken cancellationToken)
    {
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).ServiceAreas)
        {
            return NotFound();
        }

        return View(new ServiceAreasPageModel
        {
            Areas = await areas.ListAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
            Staff = await staff.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false),
        });
    }

    [HttpPost("/app/service-areas")]
    [RequirePermission(Permissions.StaffManage)]
    public async Task<IActionResult> SaveServiceArea(ServiceAreaForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).ServiceAreas)
        {
            return NotFound();
        }

        return await SaveAsync("/app/service-areas", form.Id, form.RowVersion, rowVersion =>
        {
            if (string.IsNullOrWhiteSpace(form.Name))
            {
                throw new DomainValidationException("ServiceAreas.PrefixInvalid");
            }

            var prefixes = (form.Prefixes ?? string.Empty)
                .Split([',', ';', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();
            return areas.SaveAsync(Actor, form.Id, rowVersion,
                new ServiceAreaInput(form.Name.Trim(), form.TravelMinutes, form.IsActive, prefixes, form.StaffIds ?? []), cancellationToken);
        }).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ Terms and seasons

    [HttpGet("/app/schedule-periods")]
    [RequirePermission(Permissions.BusinessManage)]
    public async Task<IActionResult> SchedulePeriods(CancellationToken cancellationToken)
    {
        var engine = await EngineAsync(cancellationToken).ConfigureAwait(false);
        if (engine.SchedulePeriodKinds.Count == 0)
        {
            return NotFound();
        }

        return View(new SchedulePeriodsPageModel
        {
            Periods = await periods.ListAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
            Kinds = engine.SchedulePeriodKinds,
        });
    }

    [HttpPost("/app/schedule-periods")]
    [RequirePermission(Permissions.BusinessManage)]
    public async Task<IActionResult> SaveSchedulePeriod(SchedulePeriodForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var engine = await EngineAsync(cancellationToken).ConfigureAwait(false);
        if (engine.SchedulePeriodKinds.Count == 0)
        {
            return NotFound();
        }

        return await SaveAsync("/app/schedule-periods", form.Id, form.RowVersion, rowVersion =>
        {
            if (string.IsNullOrWhiteSpace(form.Name) || form.StartDate is not { } start || form.EndDate is not { } end || end < start
                || !engine.SchedulePeriodKinds.Contains(form.Kind ?? string.Empty))
            {
                throw new DomainValidationException("SchedulePeriods.DatesInvalid");
            }

            return periods.SaveAsync(Actor, form.Id, rowVersion, new SchedulePeriodInput(form.Name.Trim(), form.Kind!, start, end, form.IsActive), cancellationToken);
        }).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ Resource combinations

    [HttpGet("/app/resource-combinations")]
    [RequirePermission(Permissions.ResourcesManage)]
    public async Task<IActionResult> ResourceCombinations(CancellationToken cancellationToken)
    {
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).AllowResourceCombinations)
        {
            return NotFound();
        }

        return View(new ResourceCombinationsPageModel
        {
            Combinations = await combinations.ListAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
            Resources = await resources.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false),
        });
    }

    [HttpPost("/app/resource-combinations")]
    [RequirePermission(Permissions.ResourcesManage)]
    public async Task<IActionResult> SaveResourceCombination(ResourceCombinationForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (!(await EngineAsync(cancellationToken).ConfigureAwait(false)).AllowResourceCombinations)
        {
            return NotFound();
        }

        return await SaveAsync("/app/resource-combinations", form.Id, form.RowVersion, rowVersion =>
        {
            if (string.IsNullOrWhiteSpace(form.Name))
            {
                throw new DomainValidationException("Combinations.MembersInvalid");
            }

            return combinations.SaveAsync(Actor, form.Id, rowVersion,
                new ResourceCombinationInput(form.Name.Trim(), form.IsActive, form.SortOrder, form.ResourceIds ?? []), cancellationToken);
        }).ConfigureAwait(false);
    }

    /// <summary>Creates (no id) or updates (id and row version) one record, then returns to the list with a toast.</summary>
    private async Task<IActionResult> SaveAsync(string list, int? id, string? rowVersionText, Func<byte[]?, Task<int>> save)
    {
        byte[]? rowVersion = null;
        if (id is not null && (rowVersion = ParseRowVersion(rowVersionText)) is null)
        {
            return BadRequest();
        }

        try
        {
            var saved = await save(rowVersion).ConfigureAwait(false);
            Toast("Setup.Saved");
            return Redirect(list + "#item-" + saved.ToString(CultureInfo.InvariantCulture));
        }
        catch (DomainValidationException ex)
        {
            Toast("Error." + ex.ReasonCode);
        }
        catch (ConcurrencyConflictException)
        {
            Toast("Error.ConcurrencyConflict");
        }
        catch (DuplicateKeyException)
        {
            Toast("Error.Duplicate");
        }

        return Redirect(list);
    }
}
