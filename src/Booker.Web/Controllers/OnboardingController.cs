using System.Globalization;
using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Entitlements;
using Booker.Application.Management;
using Booker.Application.Templates;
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
/// The onboarding wizard (spec §17, steps 3 to 9; steps 1 and 2 are registration). The current step is stored on
/// the business, so the wizard resumes where the owner left it. Everything it creates comes from the template's
/// defaults through the same generic repositories the management screens use: no industry-specific code.
/// </summary>
[RequirePermission(Permissions.BusinessManage)]
public sealed class OnboardingController(
    ITenantContext tenant,
    CurrentConfiguration configuration,
    ICustomFieldRepository customFields,
    IStringLocalizer<SharedResource> localizer,
    IOnboardingRepository onboarding,
    TenantConfigurationService configurationService,
    ConfigurationViewReader configurationView,
    ILocationRepository locations,
    IStaffRepository staff,
    IServiceRepository services,
    IResourceRepository resources,
    ISubscriptionEntitlementService entitlements) : ManagementControllerBase(tenant, configuration, customFields, localizer)
{
    public const int FirstStep = 3;
    public const int LastStep = 9;
    public const int Completed = 10;

    private static readonly Dictionary<string, (int Min, int Max)> RuleBounds = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["bookingRules.minNoticeMinutes"] = (0, 43200),
        ["bookingRules.maxAdvanceDays"] = (1, 730),
        ["bookingRules.cancellationNoticeMinutes"] = (0, 43200),
        ["diary.slotIntervalMinutes"] = (5, 120),
    };

    private readonly CurrentConfiguration _configuration = configuration;

    [HttpGet("/app/onboarding")]
    public async Task<IActionResult> Resume(CancellationToken cancellationToken)
    {
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        return state.Step >= Completed ? Redirect("/app") : Redirect($"/app/onboarding/{Math.Max(FirstStep, state.Step)}");
    }

    [HttpGet("/app/onboarding/{step:int}")]
    public async Task<IActionResult> Step(int step, CancellationToken cancellationToken)
    {
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        var reachable = Math.Clamp(state.Step, FirstStep, LastStep);
        if (step < FirstStep || step > LastStep || step > reachable || (step > FirstStep && state.IndustryId is null))
        {
            return Redirect($"/app/onboarding/{(state.IndustryId is null ? FirstStep : reachable)}");
        }

        return View("Step", await ModelAsync(step, state, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("/app/onboarding/3")]
    public async Task<IActionResult> Industry([FromForm] short? industryId, CancellationToken cancellationToken)
    {
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        if (industryId is { } chosen)
        {
            try
            {
                if (chosen != state.IndustryId)
                {
                    await configurationService.ApplyIndustryAsync(Tenant.TenantId, Tenant.UserId, chosen, cancellationToken).ConfigureAwait(false);
                }

                return await NextAsync(3, cancellationToken).ConfigureAwait(false);
            }
            catch (DomainValidationException ex) when (ex.ReasonCode == "IndustryNotAvailable")
            {
            }
        }

        AddError("IndustryNotAvailable");
        return View("Step", await ModelAsync(3, state, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("/app/onboarding/4")]
    public Task<IActionResult> Template(CancellationToken cancellationToken) => NextAsync(4, cancellationToken);

    [HttpPost("/app/onboarding/5")]
    public async Task<IActionResult> Hours([Bind(Prefix = "Hours")] WeekInput hours, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hours);
        var (intervals, complete) = hours.ToIntervals(allowBreaks: false);
        if (!complete)
        {
            AddError("HoursIncomplete");
        }

        foreach (var error in ManagementFeatures.ValidateWeek(intervals.ToList(), allowBreaks: false))
        {
            AddError(error.Replace(".", string.Empty, StringComparison.Ordinal));
        }

        if (intervals.Count == 0)
        {
            AddError("HoursNoneOpen");
        }

        if (!ModelState.IsValid)
        {
            var model = await ModelAsync(5, await StateAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            model.Hours = hours;
            return View("Step", model);
        }

        await InTransactionAsync(async () =>
        {
            var existing = await locations.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
            var locationId = existing.Count > 0
                ? existing[0].LocationId
                : await locations.CreateAsync(Actor, new LocationInput(Tenant.Membership.TenantDisplayName, Tenant.Membership.TimeZoneId, null, 0, null), cancellationToken).ConfigureAwait(false);
            await locations.ReplaceOpeningHoursAsync(Actor, locationId, intervals.ToList(), cancellationToken).ConfigureAwait(false);

            // Staff added later start with the business's hours; existing staff without hours get them now.
            foreach (var member in await staff.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var details = await staff.GetAsync(Tenant.TenantId, member.StaffId, cancellationToken).ConfigureAwait(false);
                if (details is { Availability.Count: 0 })
                {
                    await staff.ReplaceAvailabilityAsync(Actor, member.StaffId, intervals.ToList(), cancellationToken).ConfigureAwait(false);
                }
            }

            return locationId;
        }, cancellationToken).ConfigureAwait(false);
        return await NextAsync(5, cancellationToken).ConfigureAwait(false);
    }

    [HttpPost("/app/onboarding/6")]
    public async Task<IActionResult> Staff([FromForm] string? newName, [FromForm] string? newEmail, [FromForm] bool add, CancellationToken cancellationToken)
    {
        if (!add)
        {
            return await NextAsync(6, cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(newName) || newName.Trim().Length > 200
            || (!string.IsNullOrWhiteSpace(newEmail) && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(newEmail.Trim())))
        {
            Toast("Error.StaffNameRequired");
            return Redirect("/app/onboarding/6");
        }

        try
        {
            await AddStaffAsync(newName, newEmail, null, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainValidationException exception) when (exception.ReasonCode.StartsWith("Subscription.", StringComparison.Ordinal))
        {
            Toast("Error." + exception.ReasonCode);
            return Redirect("/app/onboarding/6");
        }

        Toast("Staff.Saved");
        return Redirect("/app/onboarding/6");
    }

    [HttpPost("/app/onboarding/7")]
    public async Task<IActionResult> Services([FromForm(Name = "rows")] List<OnboardingServiceRow>? rows, [FromForm(Name = "resourceCounts")] Dictionary<string, int>? resourceCounts, CancellationToken cancellationToken)
    {
        rows ??= [];
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        var resolved = await _configuration.GetAsync(cancellationToken).ConfigureAwait(false);
        if (resolved is null)
        {
            return Redirect($"/app/onboarding/{FirstStep}");
        }

        var features = ManagementFeatures.From(resolved);
        if (state.ServiceCount > 0)
        {
            return await NextAsync(7, cancellationToken).ConfigureAwait(false);
        }

        var templateServices = resolved.Template.Services.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var chosen = rows.Where(r => r.Include && templateServices.ContainsKey(r.Key)).ToList();
        var inputs = new List<(OnboardingServiceRow Row, TemplateService Template)>();
        foreach (var row in chosen)
        {
            var template = templateServices[row.Key];
            var probe = new ServiceInput(null, row.Name, null, row.DurationMinutes, template.PricingMode, row.Price,
                features.UsesBuffers ? template.PreparationMinutes : 0, features.UsesBuffers ? template.CleanupMinutes : 0,
                Math.Max(1, template.Capacity), "blue", true, 0, []);
            foreach (var error in features.Validate(probe))
            {
                AddError(error.Replace(".", string.Empty, StringComparison.Ordinal));
            }

            inputs.Add((row, template));
        }

        if (chosen.Count == 0)
        {
            AddError("ServicesNoneChosen");
        }

        if (!ModelState.IsValid)
        {
            var model = await ModelAsync(7, state, cancellationToken).ConfigureAwait(false);
            model.Services = rows;
            return View("Step", model);
        }

        await InTransactionAsync(async () =>
        {
            var types = await resources.ListTypesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false);
            var typeIds = types.ToDictionary(t => t.TypeKey, t => t.ResourceTypeId, StringComparer.Ordinal);

            // Only the resources the template needs, created as simple numbered items the owner can rename later. Those
            // beyond the plan's resource limit are created but not bookable, ready for an upgrade.
            if (features.UsesResources && state.ResourceCount == 0)
            {
                var bookableLeft = (await entitlements.CheckLimitAsync(Tenant.TenantId, FeatureKeys.MaximumBookableResources, 1, cancellationToken)
                    .ConfigureAwait(false)).Remaining ?? int.MaxValue;
                foreach (var type in types.Where(t => t.IsActive))
                {
                    var count = Math.Clamp(resourceCounts?.GetValueOrDefault(type.TypeKey) ?? 1, 0, 50);
                    var name = type.Name ?? await _configuration.TermAsync("Term.ResourceType." + type.TypeKey, cancellationToken: cancellationToken).ConfigureAwait(false);
                    for (var i = 1; i <= count; i++)
                    {
                        var bookable = bookableLeft-- > 0;
                        await resources.CreateAsync(Actor, new ResourceInput(type.ResourceTypeId, null, $"{name} {i}", type.DefaultCapacity, "teal", bookable, i), cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            var staffIds = (await staff.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
                .Where(s => s.IsBookable).Select(s => s.StaffId).ToList();
            var palette = ConfigurationConstants.PaletteKeys;
            var order = 0;
            foreach (var (row, template) in inputs)
            {
                var requirements = template.Requirements
                    .Where(r => (r.Kind == RequirementKind.Staff && features.UsesStaff)
                        || (r.Kind == RequirementKind.Resource && features.UsesResources && r.ResourceTypeKey is not null && typeIds.ContainsKey(r.ResourceTypeKey)))
                    .Select(r => new ServiceRequirement(r.Kind, r.Kind == RequirementKind.Resource ? typeIds[r.ResourceTypeKey!] : null, r.Quantity))
                    .ToList();
                var input = new ServiceInput(null, row.Name, null, row.DurationMinutes, template.PricingMode,
                    template.PricingMode == PricingMode.Free ? null : row.Price,
                    features.UsesBuffers ? template.PreparationMinutes : 0, features.UsesBuffers ? template.CleanupMinutes : 0,
                    Math.Max(1, template.Capacity), palette[order % palette.Count], true, order, requirements, template.Key);
                var serviceId = await services.CreateAsync(Actor, input, cancellationToken).ConfigureAwait(false);
                if (features.UsesStaff && requirements.Any(r => r.Kind == RequirementKind.Staff))
                {
                    await services.ReplaceStaffAsync(Actor, serviceId, staffIds, cancellationToken).ConfigureAwait(false);
                }

                order++;
            }

            return order;
        }, cancellationToken).ConfigureAwait(false);
        return await NextAsync(7, cancellationToken).ConfigureAwait(false);
    }

    [HttpPost("/app/onboarding/8")]
    public async Task<IActionResult> Preferences([FromForm(Name = "rules")] Dictionary<string, int>? rules, CancellationToken cancellationToken)
    {
        var state = await StateAsync(cancellationToken).ConfigureAwait(false);
        var model = await ModelAsync(8, state, cancellationToken).ConfigureAwait(false);
        foreach (var rule in model.Rules)
        {
            if (rules?.TryGetValue(rule.Path, out var value) != true)
            {
                continue;
            }

            if (value < rule.Minimum || value > rule.Maximum)
            {
                AddError("RuleOutOfRange");
                continue;
            }

            if (value != rule.Value)
            {
                try
                {
                    await configurationService.SetOverrideAsync(Tenant.TenantId, Tenant.UserId, rule.Path,
                        value.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
                }
                catch (DomainValidationException ex)
                {
                    AddError(ex.ReasonCode);
                }
            }
        }

        if (!ModelState.IsValid)
        {
            return View("Step", model);
        }

        return await NextAsync(8, cancellationToken).ConfigureAwait(false);
    }

    [HttpPost("/app/onboarding/9")]
    public async Task<IActionResult> Finish(CancellationToken cancellationToken)
    {
        await onboarding.SetStepAsync(Actor, Completed, cancellationToken).ConfigureAwait(false);
        Toast("Onboarding.Finished");
        return Redirect("/app");
    }

    private async Task<IActionResult> NextAsync(int completedStep, CancellationToken cancellationToken)
    {
        var next = completedStep + 1;
        await onboarding.SetStepAsync(Actor, next, cancellationToken).ConfigureAwait(false);
        if (next == 6)
        {
            await EnsureOwnerIsStaffAsync(cancellationToken).ConfigureAwait(false);
        }

        return Redirect($"/app/onboarding/{next}");
    }

    private async Task<OnboardingState> StateAsync(CancellationToken cancellationToken) =>
        await onboarding.GetAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();

    /// <summary>A sole trader is their own first staff member, linked to their login.</summary>
    private async Task EnsureOwnerIsStaffAsync(CancellationToken cancellationToken)
    {
        var features = await FeaturesAsync(cancellationToken).ConfigureAwait(false);
        var existing = await staff.ListAsync(Tenant.TenantId, includeInactive: true, cancellationToken).ConfigureAwait(false);
        if (!features.UsesStaff || existing.Any(s => s.UserId == Tenant.UserId))
        {
            return;
        }

        var name = User.FindFirst(BookerClaimTypes.DisplayName)?.Value ?? Tenant.Membership.TenantDisplayName;
        await AddStaffAsync(name, null, Tenant.UserId, cancellationToken).ConfigureAwait(false);
    }

    private async Task AddStaffAsync(string name, string? email, long? userId, CancellationToken cancellationToken)
    {
        var count = (await staff.ListAsync(Tenant.TenantId, includeInactive: true, cancellationToken).ConfigureAwait(false)).Count;
        var palette = ConfigurationConstants.PaletteKeys;
        await InTransactionAsync(async () =>
        {
            var staffId = await staff.CreateAsync(Actor, new StaffInput(name.Trim(), email, null, palette[count % palette.Count], true, count, userId), cancellationToken).ConfigureAwait(false);
            var all = await locations.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
            var location = all.Count > 0 ? all[0] : null;
            if (location is not null && await locations.GetAsync(Tenant.TenantId, location.LocationId, cancellationToken).ConfigureAwait(false) is { } details)
            {
                await staff.ReplaceAvailabilityAsync(Actor, staffId, details.OpeningHours.ToList(), cancellationToken).ConfigureAwait(false);
            }

            var serviceIds = (await services.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false)).Select(s => s.ServiceId).ToList();
            await staff.ReplaceServicesAsync(Actor, staffId, serviceIds, cancellationToken).ConfigureAwait(false);
            return staffId;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OnboardingModel> ModelAsync(int step, OnboardingState state, CancellationToken cancellationToken)
    {
        var resolved = await _configuration.GetAsync(cancellationToken).ConfigureAwait(false);
        var model = new OnboardingModel
        {
            Step = step,
            StoredStep = Math.Clamp(state.Step, FirstStep, LastStep),
            State = state,
            IndustryId = state.IndustryId,
            Features = resolved is null ? null : ManagementFeatures.From(resolved),
            CurrencyCode = Tenant.Membership.CurrencyCode,
        };

        switch (step)
        {
            case 3:
                model.IndustryGroups = await configurationView.IndustryGroupsAsync(cancellationToken).ConfigureAwait(false);
                break;
            case 4:
                model.Setup = await configurationView.DiarySetupAsync(cancellationToken).ConfigureAwait(false);
                break;
            case 5:
                var list = await locations.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
                var existing = list.Count > 0 ? list[0] : null;
                var hours = existing is null ? null : (await locations.GetAsync(Tenant.TenantId, existing.LocationId, cancellationToken).ConfigureAwait(false))?.OpeningHours;
                model.Hours = WeekInput.From(hours is { Count: > 0 } ? hours : ManagementFeatures.DefaultWeek());
                break;
            case 6:
                model.Staff = await staff.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            case 7:
                model.ExistingServices = await services.ListAsync(Tenant.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (resolved is not null)
                {
                    var culture = CultureInfo.CurrentUICulture.Name;
                    model.Services = [.. resolved.Template.Services.Select(s => new OnboardingServiceRow
                    {
                        Key = s.Key,
                        Name = resolved.Template.Translate(culture, $"Service.{s.Key}.Name") ?? resolved.Template.Translate("en-GB", $"Service.{s.Key}.Name") ?? s.Key,
                        DurationMinutes = s.DurationMinutes,
                        PricingMode = s.PricingMode,
                        Price = s.Price,
                    })];
                    model.ResourceTypes = model.Features!.UsesResources && state.ResourceCount == 0
                        ? [.. (await resources.ListTypesAsync(Tenant.TenantId, cancellationToken).ConfigureAwait(false)).Where(t => t.IsActive)]
                        : [];
                }

                break;
            case 8:
                model.Rules = resolved is null ? [] : Rules(resolved);
                break;
        }

        return model;
    }

    /// <summary>The whole-number settings the template lets the business change, with their current values.</summary>
    private static List<OnboardingRule> Rules(ResolvedConfiguration resolved)
    {
        var rules = new List<OnboardingRule>();
        foreach (var path in resolved.Template.Overridable)
        {
            int? value = path switch
            {
                "bookingRules.minNoticeMinutes" => resolved.BookingRules.MinNoticeMinutes,
                "bookingRules.maxAdvanceDays" => resolved.BookingRules.MaxAdvanceDays,
                "bookingRules.cancellationNoticeMinutes" => resolved.BookingRules.CancellationNoticeMinutes,
                "diary.slotIntervalMinutes" => resolved.Diary.SlotIntervalMinutes,
                _ => null,
            };
            if (value is { } fixedValue && RuleBounds.TryGetValue(path, out var bounds))
            {
                rules.Add(new OnboardingRule(path, "Rule." + path, fixedValue, bounds.Min, bounds.Max));
                continue;
            }

            // capabilities.<Code>.<parameter> with a whole-number parameter.
            var parts = path.Split('.');
            if (parts is ["capabilities", var code, var parameter]
                && CapabilityCatalog.Find(code)?.Find(parameter) is { Kind: ParameterKind.WholeNumber } definition
                && resolved.Capability(code)?.Parameter<int?>(parameter) is { } current)
            {
                rules.Add(new OnboardingRule(path, $"Capability.{code}.{parameter}", current, definition.Minimum ?? 0, definition.Maximum ?? 10000));
            }
        }

        return rules;
    }
}
