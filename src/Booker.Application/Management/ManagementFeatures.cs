using Booker.Application.Configuration;
using Booker.Domain.Configuration;
using Booker.Domain.Management;

namespace Booker.Application.Management;

/// <summary>
/// What the management screens show and accept for one business, derived only from its enabled capabilities.
/// There is no industry logic here: two businesses with the same capabilities get the same screens, and a new
/// industry needs only a template (CLAUDE.md core architectural test).
/// </summary>
public sealed record ManagementFeatures(
    bool UsesStaff,
    bool UsesResources,
    bool UsesGroupCapacity,
    int MaxCapacity,
    int DefaultGroupCapacity,
    bool UsesBuffers,
    int DefaultPreparationMinutes,
    int DefaultCleanupMinutes,
    bool UsesTimeBasedPricing,
    bool UsesServiceRecipients,
    string? RecipientTypeKey,
    bool UsesCustomerPremises,
    bool CustomerAddressRequired,
    bool UsesCustomerHistory,
    IReadOnlyList<string> TemplateResourceTypeKeys)
{
    public const string StaffAllocation = "StaffAllocation";
    public const string ResourceAllocation = "ResourceAllocation";
    public const string GroupSessions = "GroupSessions";
    public const string Buffers = "Buffers";
    public const string TimeBasedPricing = "TimeBasedPricing";
    public const string ServiceRecipients = "ServiceRecipients";
    public const string CustomerPremises = "CustomerPremises";
    public const string CustomerHistory = "CustomerHistory";

    /// <summary>Features for a business that has not chosen an industry yet: staff-based, no optional capabilities.</summary>
    public static ManagementFeatures Default { get; } = new(
        UsesStaff: true, UsesResources: false, UsesGroupCapacity: false, MaxCapacity: 1, DefaultGroupCapacity: 1, UsesBuffers: false,
        DefaultPreparationMinutes: 0, DefaultCleanupMinutes: 0, UsesTimeBasedPricing: false, UsesServiceRecipients: false,
        RecipientTypeKey: null, UsesCustomerPremises: false, CustomerAddressRequired: false, UsesCustomerHistory: true,
        TemplateResourceTypeKeys: []);

    public static ManagementFeatures From(ResolvedConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var group = configuration.Capability(GroupSessions);
        var buffers = configuration.Capability(Buffers);
        var recipients = configuration.Capability(ServiceRecipients);
        var premises = configuration.Capability(CustomerPremises);
        var resources = configuration.Capability(ResourceAllocation);

        return new ManagementFeatures(
            UsesStaff: configuration.IsEnabled(StaffAllocation),
            UsesResources: resources is not null,
            UsesGroupCapacity: group is not null,
            MaxCapacity: group?.Parameter<int?>("maxCapacity") ?? 1,
            DefaultGroupCapacity: group?.Parameter<int?>("defaultCapacity") ?? 1,
            UsesBuffers: buffers is not null,
            DefaultPreparationMinutes: buffers?.Parameter<int?>("preparationMinutes") ?? 0,
            DefaultCleanupMinutes: buffers?.Parameter<int?>("cleanupMinutes") ?? 0,
            UsesTimeBasedPricing: configuration.IsEnabled(TimeBasedPricing),
            UsesServiceRecipients: recipients is not null,
            RecipientTypeKey: recipients?.Parameter<string>("recipientTypeKey"),
            UsesCustomerPremises: premises is not null,
            CustomerAddressRequired: premises?.Parameter<bool?>("addressRequired") ?? false,
            UsesCustomerHistory: configuration.IsEnabled(CustomerHistory),
            TemplateResourceTypeKeys: resources?.Parameter<string[]>("resourceTypeKeys") ?? []);
    }

    /// <summary>Pricing modes this business can choose.</summary>
    public IReadOnlyList<PricingMode> PricingModes =>
        UsesTimeBasedPricing ? [PricingMode.Fixed, PricingMode.PerHour, PricingMode.Free] : [PricingMode.Fixed, PricingMode.Free];

    /// <summary>Validates a service against the business's capabilities. Returns reason codes (empty when valid).</summary>
    public IReadOnlyList<string> Validate(ServiceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            errors.Add("Service.NameRequired");
        }

        if (input.DurationMinutes is < 5 or > 1440 || input.DurationMinutes % 5 != 0)
        {
            errors.Add("Service.DurationInvalid");
        }

        if (input.PricingMode == PricingMode.PerHour && !UsesTimeBasedPricing)
        {
            errors.Add("Service.PricingModeNotAvailable");
        }

        if (input.PricingMode != PricingMode.Free && input.PriceAmount is null or < 0)
        {
            errors.Add("Service.PriceRequired");
        }

        if (input.Capacity < 1 || input.Capacity > Math.Max(1, MaxCapacity) || (input.Capacity > 1 && !UsesGroupCapacity))
        {
            errors.Add("Service.CapacityInvalid");
        }

        if ((input.PreparationMinutes != 0 || input.CleanupMinutes != 0) && !UsesBuffers)
        {
            errors.Add("Service.BuffersNotAvailable");
        }

        if (input.PreparationMinutes is < 0 or > 240 || input.CleanupMinutes is < 0 or > 240)
        {
            errors.Add("Service.BufferInvalid");
        }

        if (!ManagementRules.IsPaletteKey(input.ColourKey))
        {
            errors.Add("Colour.Invalid");
        }

        if (input.Requirements.Any(r => r.Quantity is < 1 or > 20)
            || input.Requirements.Any(r => (r.Kind == RequirementKind.Resource) != (r.ResourceTypeId is not null)))
        {
            errors.Add("Service.RequirementInvalid");
        }

        if (input.Requirements.Any(r => r.Kind == RequirementKind.Resource) && !UsesResources)
        {
            errors.Add("Service.ResourcesNotAvailable");
        }

        if (input.Requirements.Any(r => r.Kind == RequirementKind.Staff) && !UsesStaff)
        {
            errors.Add("Service.StaffNotAvailable");
        }

        return errors;
    }

    /// <summary>The default requirements for a new service: one member of staff when the business allocates staff.</summary>
    public IReadOnlyList<ServiceRequirement> DefaultRequirements() =>
        UsesStaff ? [new ServiceRequirement(RequirementKind.Staff, null, 1)] : [];

    /// <summary>Weekly intervals must be valid, must not overlap and, for breaks, must sit inside working time.</summary>
    public static IReadOnlyList<string> ValidateWeek(IReadOnlyCollection<WeeklyInterval> intervals, bool allowBreaks)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        var errors = new List<string>();
        if (intervals.Any(i => !i.IsValid))
        {
            errors.Add("Hours.IntervalInvalid");
        }

        if (!allowBreaks && intervals.Any(i => i.Kind == IntervalKind.Break))
        {
            errors.Add("Hours.BreaksNotAllowed");
        }

        if (ManagementRules.HaveOverlaps(intervals))
        {
            errors.Add("Hours.Overlap");
        }

        var working = intervals.Where(i => i.Kind == IntervalKind.Working).ToList();
        if (intervals.Where(i => i.Kind == IntervalKind.Break)
            .Any(b => !working.Any(w => w.DayOfWeek == b.DayOfWeek && w.Start <= b.Start && w.End >= b.End)))
        {
            errors.Add("Hours.BreakOutsideHours");
        }

        return errors;
    }

    /// <summary>Monday to Friday, 09:00 to 17:00: the default opening hours for a new business.</summary>
    public static IReadOnlyList<WeeklyInterval> DefaultWeek() =>
        [.. Enumerable.Range(1, 5).Select(d => new WeeklyInterval(d, new TimeOnly(9, 0), new TimeOnly(17, 0)))];

    /// <summary>Whether a palette key is acceptable for a record.</summary>
    public static bool IsColour(string? key) => key is not null && ConfigurationConstants.PaletteKeys.Contains(key);
}
