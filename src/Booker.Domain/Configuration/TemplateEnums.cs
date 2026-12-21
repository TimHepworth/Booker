namespace Booker.Domain.Configuration;

public enum DiaryView
{
    Day,
    Week,
    Month,
    Agenda,
}

public enum DiaryColumnType
{
    Staff,
    Resource,
    Location,
    None,
}

public enum InitialAppointmentStatus
{
    Confirmed,
    Pending,
}

public enum PricingMode
{
    Fixed,
    PerHour,
    Free,
}

public enum RequirementKind
{
    Staff,
    Resource,
}

public enum FieldEntity
{
    Customer,
    Appointment,
    ServiceRecipient,
    Resource,
    Staff,
}

public enum FieldDataType
{
    Text,
    MultilineText,
    Number,
    Date,
    Boolean,
    Choice,
}

public enum PublicBookingStep
{
    Service,
    Class,
    Resource,
    Staff,
    Duration,
    Date,
    DateTime,
    Participants,
    Recipient,
    Details,
    Review,
    Payment,
}

public enum ColourBy
{
    Service,
    Staff,
    Resource,
    Status,
}

public enum TemplateVersionStatus
{
    Draft,
    Published,
    Retired,
}

/// <summary>Platform constants that templates refer to (ARCHITECTURE §7.5, §13).</summary>
public static class ConfigurationConstants
{
    /// <summary>Base appointment statuses that sub-statuses map to.</summary>
    public static readonly IReadOnlyList<string> BaseStatuses = ["Pending", "Confirmed", "CheckedIn", "InProgress", "Completed", "Cancelled", "NoShow"];

    /// <summary>Palette colour keys (light and dark values live in tokens.css). Templates never use raw colours.</summary>
    public static readonly IReadOnlyList<string> PaletteKeys = ["blue", "teal", "green", "amber", "red", "purple", "pink", "slate"];

    /// <summary>Terms every template must define for every supported culture.</summary>
    public static readonly IReadOnlyList<string> AlwaysRequiredTerms = ["Term.Appointment", "Term.Customer", "Term.Staff", "Term.Service", "Term.Location"];
}
