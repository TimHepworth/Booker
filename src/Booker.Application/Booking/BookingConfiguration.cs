using Booker.Application.Configuration;
using Booker.Domain.Configuration;

namespace Booker.Application.Booking;

public enum AllocationMode
{
    /// <summary>The capability is off: nothing of this kind is allocated.</summary>
    None,

    /// <summary>Allocated when the service asks for it; a booking without it is still valid.</summary>
    Optional,

    /// <summary>Every booking must have it.</summary>
    Required,
}

/// <summary>
/// What the booking engine needs to know about one business, as flags and numbers (ARCHITECTURE §7.1). Built from
/// the resolved configuration (template, overrides, subscription filter) outside the engine. It never names an
/// industry, a template or a subscription plan, so the engine has nothing to branch on but capabilities.
/// </summary>
public sealed record BookingConfiguration
{
    public required string TimeZoneId { get; init; }

    public required string CurrencyCode { get; init; }

    public AllocationMode StaffMode { get; init; } = AllocationMode.Required;

    public bool AllowAnyStaff { get; init; } = true;

    public int MaxStaffPerBooking { get; init; } = 1;

    public AllocationMode ResourceMode { get; init; } = AllocationMode.None;

    public bool AllowAnyResource { get; init; } = true;

    public bool GroupSessions { get; init; }

    public int DefaultGroupCapacity { get; init; } = 1;

    public int MaxGroupCapacity { get; init; } = 1;

    public bool AllowMultiplePlaces { get; init; }

    public int MaxServicesPerBooking { get; init; } = 1;

    public bool UsesBuffers { get; init; }

    public int TravelMinutes { get; init; }

    public bool CustomerPremises { get; init; }

    public bool CustomerAddressRequired { get; init; }

    public bool VariableDuration { get; init; }

    public int MinDurationMinutes { get; init; } = 5;

    public int MaxDurationMinutes { get; init; } = 1440;

    public int DurationStepMinutes { get; init; } = 5;

    public bool CustomerSelectsDuration { get; init; }

    public int PricingUnitMinutes { get; init; } = 60;

    public bool PricingRoundsUp { get; init; } = true;

    public string DepositMode { get; init; } = "None";

    public decimal? DepositValue { get; init; }

    public bool RecipientRequired { get; init; }

    public bool UsesRecipients { get; init; }

    public int MinNoticeMinutes { get; init; }

    public int MaxAdvanceDays { get; init; } = 365;

    public int CancellationNoticeMinutes { get; init; }

    public string StaffInitialStatus { get; init; } = "Confirmed";

    public string PublicInitialStatus { get; init; } = "Confirmed";

    public bool AllowDoubleBookingByStaff { get; init; }

    public int SlotIntervalMinutes { get; init; } = 15;

    public int HoldMinutes { get; init; } = 15;

    /// <summary>Sub-status code → the platform status it belongs to (template statuses).</summary>
    public IReadOnlyDictionary<string, string> SubStatuses { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The configuration of a business that has not chosen an industry: one staff member per appointment and
    /// nothing optional.
    /// </summary>
    public static BookingConfiguration Basic(string timeZoneId, string currencyCode) =>
        new() { TimeZoneId = timeZoneId, CurrencyCode = currencyCode };

    /// <summary>Reads capabilities and booking rules; the only place that knows capability parameter names.</summary>
    public static BookingConfiguration From(ResolvedConfiguration configuration, string timeZoneId, string currencyCode)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var staff = configuration.Capability("StaffAllocation");
        var resources = configuration.Capability("ResourceAllocation");
        var group = configuration.Capability("GroupSessions");
        var multiple = configuration.Capability("MultipleServices");
        var buffers = configuration.Capability("Buffers");
        var travel = configuration.Capability("TravelBuffer");
        var premises = configuration.Capability("CustomerPremises");
        var variable = configuration.Capability("VariableDuration");
        var timePricing = configuration.Capability("TimeBasedPricing");
        var deposits = configuration.Capability("Deposits");
        var recipients = configuration.Capability("ServiceRecipients");
        var rules = configuration.BookingRules;

        return new BookingConfiguration
        {
            TimeZoneId = timeZoneId,
            CurrencyCode = currencyCode,
            StaffMode = staff is null ? AllocationMode.None : Mode(staff.Parameter<string>("mode")),
            AllowAnyStaff = staff?.Parameter<bool?>("allowAnyStaff") ?? true,
            MaxStaffPerBooking = staff?.Parameter<int?>("maxStaffPerBooking") ?? 1,
            ResourceMode = resources is null ? AllocationMode.None : Mode(resources.Parameter<string>("mode")),
            AllowAnyResource = resources?.Parameter<bool?>("allowAnyResource") ?? true,
            GroupSessions = group is not null,
            DefaultGroupCapacity = group?.Parameter<int?>("defaultCapacity") ?? 1,
            MaxGroupCapacity = group?.Parameter<int?>("maxCapacity") ?? 1,
            AllowMultiplePlaces = group?.Parameter<bool?>("allowCustomerToBookMultiplePlaces") ?? false,
            MaxServicesPerBooking = multiple?.Parameter<int?>("maxServicesPerBooking") ?? 1,
            UsesBuffers = buffers is not null,
            TravelMinutes = travel?.Parameter<int?>("defaultMinutes") ?? 0,
            CustomerPremises = premises is not null,
            CustomerAddressRequired = premises?.Parameter<bool?>("addressRequired") ?? false,
            VariableDuration = variable is not null,
            MinDurationMinutes = variable?.Parameter<int?>("minMinutes") ?? 5,
            MaxDurationMinutes = variable?.Parameter<int?>("maxMinutes") ?? 1440,
            DurationStepMinutes = variable?.Parameter<int?>("stepMinutes") ?? 5,
            CustomerSelectsDuration = variable?.Parameter<bool?>("customerSelectable") ?? false,
            PricingUnitMinutes = timePricing?.Parameter<int?>("unitMinutes") ?? 60,
            PricingRoundsUp = timePricing?.Parameter<bool?>("roundUp") ?? true,
            DepositMode = deposits?.Parameter<string>("defaultMode") ?? "None",
            DepositValue = deposits?.Parameter<decimal?>("defaultValue"),
            UsesRecipients = recipients is not null,
            RecipientRequired = recipients?.Parameter<bool?>("required") ?? false,
            MinNoticeMinutes = rules.MinNoticeMinutes,
            MaxAdvanceDays = rules.MaxAdvanceDays,
            CancellationNoticeMinutes = rules.CancellationNoticeMinutes,
            StaffInitialStatus = rules.DefaultInitialStatus.ToString(),
            PublicInitialStatus = rules.PublicInitialStatus.ToString(),
            AllowDoubleBookingByStaff = rules.AllowDoubleBookingByStaff,
            SlotIntervalMinutes = configuration.Diary.SlotIntervalMinutes,
            SubStatuses = configuration.Template.Statuses.ToDictionary(s => s.Code, s => s.BaseStatus, StringComparer.Ordinal),
        };
    }

    private static AllocationMode Mode(string? value) => value switch
    {
        "None" => AllocationMode.None,
        "Optional" => AllocationMode.Optional,
        _ => AllocationMode.Required,
    };
}

/// <summary>Gives the engine a business's booking configuration. Tests can supply any configuration.</summary>
public interface IBookingConfigurationProvider
{
    Task<BookingConfiguration> GetAsync(int tenantId, CancellationToken cancellationToken = default);
}
