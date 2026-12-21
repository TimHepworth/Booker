namespace Booker.Domain.Configuration;

public enum ParameterKind
{
    Boolean,
    WholeNumber,
    Amount,
    Text,
    Choice,
    ChoiceList,
    TextList,
}

/// <summary>One parameter of a capability. Templates may set only declared parameters, within these bounds.</summary>
public sealed record CapabilityParameter(
    string Name,
    ParameterKind Kind,
    object? Default = null,
    bool Required = false,
    bool Nullable = false,
    int? Minimum = null,
    int? Maximum = null,
    IReadOnlyList<string>? AllowedValues = null);

/// <summary>A generic, code-implemented engine capability (TEMPLATE_SCHEMA §2).</summary>
public sealed record CapabilityDefinition(
    string Code,
    string SchemaVersion,
    IReadOnlyList<CapabilityParameter> Parameters,
    IReadOnlyList<string> RequiredFeatureKeys)
{
    /// <summary>A parameter value that switches the capability off although it is enabled (for example a mode of None).</summary>
    public (string Parameter, string Value)? InactiveWhen { get; init; }

    public CapabilityParameter? Find(string name) => Parameters.FirstOrDefault(p => p.Name == name);
}

/// <summary>
/// The capability catalogue, owned by code. Adding a capability is a core engine change (spec §42):
/// it needs an ADR, generic tests and a retest of every template. KB_Capabilities is seeded from the same
/// list (database/seed/004_Capabilities.sql) and a test keeps the two in step.
/// </summary>
public static class CapabilityCatalog
{
    public const string SchemaVersion = "1.0";

    public static readonly IReadOnlyList<string> RecurrenceFrequencies = ["Daily", "Weekly", "Fortnightly", "Monthly"];

    public static readonly IReadOnlyList<CapabilityDefinition> All =
    [
        Define("StaffAllocation", [],
            new CapabilityParameter("mode", ParameterKind.Choice, "Required", AllowedValues: ["Required", "Optional", "None"]),
            new CapabilityParameter("allowAnyStaff", ParameterKind.Boolean, true),
            new CapabilityParameter("maxStaffPerBooking", ParameterKind.WholeNumber, 1, Minimum: 1, Maximum: 10)) with { InactiveWhen = ("mode", "None") },
        Define("ResourceAllocation", ["ResourceScheduling"],
            new CapabilityParameter("mode", ParameterKind.Choice, "Required", AllowedValues: ["Required", "Optional"]),
            new CapabilityParameter("resourceTypeKeys", ParameterKind.TextList, Array.Empty<string>()),
            new CapabilityParameter("allowAnyResource", ParameterKind.Boolean, true),
            new CapabilityParameter("allowCombinations", ParameterKind.Boolean, false)),
        Define("GroupSessions", ["GroupBookings"],
            new CapabilityParameter("defaultCapacity", ParameterKind.WholeNumber, 10, Minimum: 1, Maximum: 1000),
            new CapabilityParameter("maxCapacity", ParameterKind.WholeNumber, 100, Minimum: 1, Maximum: 1000),
            new CapabilityParameter("allowCustomerToBookMultiplePlaces", ParameterKind.Boolean, false)),
        Define("AttendanceTracking", [],
            new CapabilityParameter("statuses", ParameterKind.ChoiceList, new[] { "Attended", "Absent", "Late" }, AllowedValues: ["Attended", "Absent", "Late", "Excused"])),
        Define("WaitingList", ["WaitingLists"],
            new CapabilityParameter("autoOffer", ParameterKind.Boolean, true),
            new CapabilityParameter("offerExpiryMinutes", ParameterKind.WholeNumber, 120, Minimum: 5, Maximum: 10080)),
        Define("MultipleServices", [],
            new CapabilityParameter("maxServicesPerBooking", ParameterKind.WholeNumber, 3, Minimum: 2, Maximum: 10),
            new CapabilityParameter("sequential", ParameterKind.Boolean, true)),
        Define("Buffers", [],
            new CapabilityParameter("preparationMinutes", ParameterKind.WholeNumber, 0, Minimum: 0, Maximum: 240),
            new CapabilityParameter("cleanupMinutes", ParameterKind.WholeNumber, 0, Minimum: 0, Maximum: 240),
            new CapabilityParameter("showInDiary", ParameterKind.Boolean, true)),
        Define("TravelBuffer", [],
            new CapabilityParameter("defaultMinutes", ParameterKind.WholeNumber, 30, Minimum: 0, Maximum: 480),
            new CapabilityParameter("source", ParameterKind.Choice, "Fixed", AllowedValues: ["Fixed", "PerServiceArea"])),
        Define("CustomerPremises", [],
            new CapabilityParameter("addressRequired", ParameterKind.Boolean, true)),
        Define("ServiceAreas", [],
            new CapabilityParameter("matchBy", ParameterKind.Choice, "PostalCodePrefix", AllowedValues: ["PostalCodePrefix"])),
        Define("VariableDuration", [],
            new CapabilityParameter("minMinutes", ParameterKind.WholeNumber, Required: true, Minimum: 5, Maximum: 1440),
            new CapabilityParameter("maxMinutes", ParameterKind.WholeNumber, Required: true, Minimum: 5, Maximum: 1440),
            new CapabilityParameter("stepMinutes", ParameterKind.WholeNumber, Required: true, Minimum: 5, Maximum: 240),
            new CapabilityParameter("customerSelectable", ParameterKind.Boolean, true)),
        Define("TimeBasedPricing", [],
            new CapabilityParameter("unitMinutes", ParameterKind.WholeNumber, 60, Minimum: 5, Maximum: 1440),
            new CapabilityParameter("roundUp", ParameterKind.Boolean, true)),
        Define("Deposits", ["StripeCustomerPayments", "Deposits"],
            new CapabilityParameter("defaultMode", ParameterKind.Choice, "None", AllowedValues: ["None", "Fixed", "Percent", "Full"]),
            new CapabilityParameter("defaultValue", ParameterKind.Amount, Nullable: true)),
        Define("Recurrence", ["RecurringAppointments"],
            new CapabilityParameter("allowedFrequencies", ParameterKind.ChoiceList, new[] { "Weekly" }, AllowedValues: RecurrenceFrequencies),
            new CapabilityParameter("maxOccurrences", ParameterKind.WholeNumber, 52, Minimum: 2, Maximum: 520),
            new CapabilityParameter("horizonWeeks", ParameterKind.WholeNumber, 12, Minimum: 1, Maximum: 104)),
        Define("SessionPackages", ["SessionPackages"],
            new CapabilityParameter("allowPackageRedemptionOnline", ParameterKind.Boolean, true)),
        Define("ServiceRecipients", [],
            new CapabilityParameter("recipientTypeKey", ParameterKind.Text, Required: true),
            new CapabilityParameter("required", ParameterKind.Boolean, false),
            new CapabilityParameter("fieldSetKey", ParameterKind.Text, Nullable: true)),
        Define("ConfidentialDetails", [],
            new CapabilityParameter("visibleToPermissions", ParameterKind.TextList, new[] { "Appointments.ViewConfidential" }),
            new CapabilityParameter("hideServiceNameInNotifications", ParameterKind.Boolean, true)),
        Define("OnlineMeetings", [],
            new CapabilityParameter("linkRequired", ParameterKind.Boolean, false)),
        Define("LinkedAppointments", [],
            new CapabilityParameter("kinds", ParameterKind.ChoiceList, new[] { "FollowUp" }, AllowedValues: ["FollowUp", "Collection"]),
            new CapabilityParameter("defaultFollowUpDays", ParameterKind.WholeNumber, Nullable: true, Minimum: 1, Maximum: 730)),
        Define("JobStages", []),
        Define("SchedulePeriods", [],
            new CapabilityParameter("kinds", ParameterKind.ChoiceList, new[] { "Term" }, AllowedValues: ["Term", "Season", "Course"])),
        Define("CustomerHistory", []),
    ];

    private static readonly Dictionary<string, CapabilityDefinition> ByCode = All.ToDictionary(c => c.Code, StringComparer.Ordinal);

    public static CapabilityDefinition? Find(string code) => ByCode.GetValueOrDefault(code);

    private static CapabilityDefinition Define(string code, string[] features, params CapabilityParameter[] parameters) =>
        new(code, SchemaVersion, parameters, features);
}
