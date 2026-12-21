using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Booker.Domain.Configuration;

namespace Booker.Application.Templates;

// The template import/export format, schema 1.0 (TEMPLATE_SCHEMA §3). Parsed strictly: unknown
// properties, missing required properties and wrong types are errors.

public sealed class TemplateDocument
{
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }

    public required string SchemaVersion { get; init; }

    public required TemplateHeader Template { get; init; }

    public required DiarySection Diary { get; init; }

    /// <summary>Keyed by capability code; each value is { "enabled": bool, ...parameters }.</summary>
    public Dictionary<string, JsonObject> Capabilities { get; init; } = [];

    public BookingRulesSection BookingRules { get; init; } = new();

    public List<ResourceTypeSection> ResourceTypes { get; init; } = [];

    public List<DefaultServiceSection> DefaultServices { get; init; } = [];

    public List<FieldSection> Fields { get; init; } = [];

    public List<StatusSection> Statuses { get; init; } = [];

    public required PublicBookingSection PublicBooking { get; init; }

    public DisplaySection Display { get; init; } = new();

    /// <summary>Culture → term key → [singular, plural].</summary>
    public required Dictionary<string, Dictionary<string, string[]>> Terminology { get; init; }

    /// <summary>Culture → text key → text.</summary>
    public Dictionary<string, Dictionary<string, string>> Translations { get; init; } = [];

    /// <summary>Paths a business may override, for example "capabilities.Buffers.cleanupMinutes" or "terminology.*".</summary>
    public List<string> Overridable { get; init; } = [];
}

public sealed class TemplateHeader
{
    public required string Code { get; init; }

    public required int Version { get; init; }

    public required string Category { get; init; }

    public List<string> Industries { get; init; } = [];
}

public sealed class DiarySection
{
    public required DiaryView DefaultView { get; init; }

    public required DiaryColumnType ColumnType { get; init; }

    public required int DefaultDurationMinutes { get; init; }

    public required int SlotIntervalMinutes { get; init; }

    public string DayStartLocal { get; init; } = "08:00";

    public string DayEndLocal { get; init; } = "20:00";

    public DiaryView MobileDefaultView { get; init; } = DiaryView.Agenda;
}

public sealed class BookingRulesSection
{
    public int MinNoticeMinutes { get; init; } = 60;

    public int MaxAdvanceDays { get; init; } = 90;

    public int CancellationNoticeMinutes { get; init; } = 1440;

    public InitialAppointmentStatus DefaultInitialStatus { get; init; } = InitialAppointmentStatus.Confirmed;

    public InitialAppointmentStatus PublicInitialStatus { get; init; } = InitialAppointmentStatus.Confirmed;

    public bool AllowDoubleBookingByStaff { get; init; }
}

public sealed class ResourceTypeSection
{
    public required string Key { get; init; }

    public bool Pooled { get; init; }

    public int DefaultCapacity { get; init; } = 1;
}

public sealed class DefaultServiceSection
{
    public required string Key { get; init; }

    public required int DurationMinutes { get; init; }

    public PricingMode PricingMode { get; init; } = PricingMode.Fixed;

    public decimal? Price { get; init; }

    public int PreparationMinutes { get; init; }

    public int CleanupMinutes { get; init; }

    public int Capacity { get; init; } = 1;

    public List<RequirementSection> Requirements { get; init; } = [];
}

public sealed class RequirementSection
{
    public required RequirementKind Kind { get; init; }

    public string? ResourceTypeKey { get; init; }

    public int Quantity { get; init; } = 1;
}

public sealed class FieldSection
{
    public required string Key { get; init; }

    public required FieldEntity Entity { get; init; }

    public required FieldDataType Type { get; init; }

    public bool Required { get; init; }

    public int? MaxLength { get; init; }

    public decimal? Min { get; init; }

    public decimal? Max { get; init; }

    public bool CountsAsAttendees { get; init; }

    public bool ShowInDiary { get; init; }

    public bool ShowInPublicBooking { get; init; }

    public int SortOrder { get; init; }

    /// <summary>Choice fields only: option keys in display order.</summary>
    public List<string> Options { get; init; } = [];
}

public sealed class StatusSection
{
    public required string Code { get; init; }

    public required string BaseStatus { get; init; }

    public string ColourKey { get; init; } = "slate";
}

public sealed class PublicBookingSection
{
    public required List<PublicBookingStep> Steps { get; init; }
}

public sealed class DisplaySection
{
    public List<string> AppointmentLabel { get; init; } = ["customer", "service"];

    public List<string> TooltipFields { get; init; } = [];

    public ColourBy ColourBy { get; init; } = ColourBy.Service;

    /// <summary>Service or status key → palette key.</summary>
    public Dictionary<string, string> Palette { get; init; } = [];
}
