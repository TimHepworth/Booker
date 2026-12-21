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

/// <summary>Services: categories, durations, pricing, buffers, requirements and online visibility. Requires Services.Manage.</summary>
[RequirePermission(Permissions.ServicesManage)]
public sealed class ServicesController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    IServiceRepository services,
    IResourceRepository resources,
    IStaffRepository staff) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    [HttpGet("/app/services")]
    public async Task<IActionResult> Index([FromQuery] bool inactive, CancellationToken cancellationToken) => View(new ServiceListModel
    {
        Services = await services.ListAsync(Tenant.TenantId, inactive, cancellationToken).ConfigureAwait(false),
        Categories = await services.ListCategoriesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
        ShowInactive = inactive,
    });

    [HttpGet("/app/services/new")]
    public async Task<IActionResult> New(CancellationToken cancellationToken)
    {
        var features = await FeaturesAsync(cancellationToken).ConfigureAwait(false);
        var page = await PageAsync(new ServiceForm
        {
            NeedsStaff = features.UsesStaff,
            Capacity = features.UsesGroupCapacity ? features.DefaultGroupCapacity : 1,
            PreparationMinutes = features.DefaultPreparationMinutes,
            CleanupMinutes = features.DefaultCleanupMinutes,
        }, cancellationToken).ConfigureAwait(false);
        page.Form.StaffIds = [.. page.Staff.Where(s => s.IsBookable).Select(s => s.StaffId)];
        return View("Edit", page);
    }

    [HttpPost("/app/services/new")]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] ServiceForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        form.ServiceId = null;
        var page = await PageAsync(form, cancellationToken).ConfigureAwait(false);
        var input = Validate(page);
        if (input is null)
        {
            return View("Edit", page);
        }

        try
        {
            await InTransactionAsync(async () =>
            {
                var id = await services.CreateAsync(Actor, input, cancellationToken).ConfigureAwait(false);
                if (page.Features.UsesStaff)
                {
                    await services.ReplaceStaffAsync(Actor, id, form.StaffIds, cancellationToken).ConfigureAwait(false);
                }

                return id;
            }, cancellationToken).ConfigureAwait(false);

            Toast("Services.Saved");
            return Redirect("/app/services");
        }
        catch (BookerException ex) when (TryHandle(ex))
        {
            return View("Edit", page);
        }
    }

    [HttpGet("/app/services/{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var details = await services.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return NotFound();
        }

        var s = details.Service;
        return View(await PageAsync(new ServiceForm
        {
            ServiceId = s.ServiceId,
            RowVersion = RowVersionText(s.RowVersion),
            Name = s.Name,
            Description = s.Description,
            ServiceCategoryId = s.ServiceCategoryId,
            DurationMinutes = s.DurationMinutes,
            PricingMode = s.PricingMode,
            PriceAmount = s.PriceAmount,
            PreparationMinutes = s.PreparationMinutes,
            CleanupMinutes = s.CleanupMinutes,
            Capacity = s.Capacity,
            ColourKey = s.ColourKey,
            IsOnlineBookable = s.IsOnlineBookable,
            IsActive = s.IsActive,
            SortOrder = s.SortOrder,
            NeedsStaff = details.Requirements.Any(r => r.Kind == RequirementKind.Staff),
            ResourceTypeIds = [.. details.Requirements.Where(r => r.ResourceTypeId is not null).Select(r => r.ResourceTypeId!.Value)],
            StaffIds = [.. details.StaffIds],
        }, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("/app/services/{id:int}")]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Form")] ServiceForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var rowVersion = ParseRowVersion(form.RowVersion);
        if (rowVersion is null)
        {
            return BadRequest();
        }

        form.ServiceId = id;
        var page = await PageAsync(form, cancellationToken).ConfigureAwait(false);
        var current = await services.GetAsync(Tenant.TenantId, id, cancellationToken).ConfigureAwait(false);
        var input = Validate(page, current?.Requirements);
        if (input is null)
        {
            return View("Edit", page);
        }

        try
        {
            await InTransactionAsync(async () =>
            {
                await services.UpdateAsync(Actor, id, rowVersion, input, cancellationToken).ConfigureAwait(false);
                if (page.Features.UsesStaff)
                {
                    await services.ReplaceStaffAsync(Actor, id, form.StaffIds, cancellationToken).ConfigureAwait(false);
                }

                return id;
            }, cancellationToken).ConfigureAwait(false);

            Toast("Services.Saved");
            return Redirect("/app/services");
        }
        catch (BookerException ex) when (TryHandle(ex))
        {
            return View("Edit", page);
        }
    }

    [HttpPost("/app/services/categories")]
    public async Task<IActionResult> SaveCategory([FromForm] int? categoryId, [FromForm] string? name, [FromForm] int sortOrder, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            Toast("Error.CategoryNameRequired");
            return Redirect("/app/services#categories");
        }

        try
        {
            await services.SaveCategoryAsync(Actor, categoryId, name, Math.Clamp(sortOrder, 0, 999), cancellationToken).ConfigureAwait(false);
            Toast("Categories.Saved");
        }
        catch (DuplicateKeyException)
        {
            Toast("Error.CategoryDuplicate");
        }

        return Redirect("/app/services#categories");
    }

    [HttpPost("/app/services/categories/{categoryId:int}/delete")]
    public async Task<IActionResult> DeleteCategory(int categoryId, CancellationToken cancellationToken)
    {
        await services.DeleteCategoryAsync(Actor, categoryId, cancellationToken).ConfigureAwait(false);
        Toast("Categories.Deleted");
        return Redirect("/app/services#categories");
    }

    private async Task<ServicePageModel> PageAsync(ServiceForm form, CancellationToken cancellationToken)
    {
        var features = await FeaturesAsync(cancellationToken).ConfigureAwait(false);
        return new ServicePageModel
        {
            Form = form,
            Features = features,
            Categories = await services.ListCategoriesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false),
            ResourceTypes = features.UsesResources
                ? [.. (await resources.ListTypesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).Where(t => t.IsActive)]
                : [],
            Staff = features.UsesStaff ? await staff.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false) : [],
            CurrencyCode = Tenant.Membership.CurrencyCode,
        };
    }

    /// <summary>Builds the service from the form and checks it against the business's capabilities.</summary>
    /// <remarks>
    /// The form says only whether staff and which resource types are needed. Requirements that stay keep their
    /// quantity and the part of the service they cover (offsets), which are set outside this form.
    /// </remarks>
    private ServiceInput? Validate(ServicePageModel page, IReadOnlyList<ServiceRequirement>? existing = null)
    {
        existing ??= [];
        var form = page.Form;
        if (!page.Features.UsesBuffers)
        {
            (form.PreparationMinutes, form.CleanupMinutes) = (0, 0);
            ModelState.Remove("Form.PreparationMinutes");
            ModelState.Remove("Form.CleanupMinutes");
        }

        if (!page.Features.UsesGroupCapacity)
        {
            form.Capacity = 1;
            ModelState.Remove("Form.Capacity");
        }

        var requirements = new List<ServiceRequirement>();
        if (page.Features.UsesStaff && form.NeedsStaff)
        {
            var staffRows = existing.Where(r => r.Kind == RequirementKind.Staff).ToList();
            requirements.AddRange(staffRows.Count > 0 ? staffRows : [new ServiceRequirement(RequirementKind.Staff, null, 1)]);
        }

        foreach (var typeId in form.ResourceTypeIds.Distinct())
        {
            var typeRows = existing.Where(r => r.Kind == RequirementKind.Resource && r.ResourceTypeId == typeId).ToList();
            requirements.AddRange(typeRows.Count > 0 ? typeRows : [new ServiceRequirement(RequirementKind.Resource, typeId, 1)]);
        }
        var input = form.ToInput(requirements);
        foreach (var error in page.Features.Validate(input))
        {
            AddError(error.Replace(".", string.Empty, StringComparison.Ordinal));
        }

        return ModelState.IsValid ? input : null;
    }
}
