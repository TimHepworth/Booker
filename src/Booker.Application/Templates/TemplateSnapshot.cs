using System.Text.Json.Nodes;
using Booker.Domain.Configuration;

namespace Booker.Application.Templates;

/// <summary>Identity and state of one stored template version.</summary>
public sealed record TemplateVersionInfo(int TemplateVersionId, int VersionNumber, TemplateVersionStatus Status, byte[] SourceHash);

/// <summary>Diary settings of a template version, after any business overrides.</summary>
public sealed record DiarySettings(
    DiaryView DefaultView,
    DiaryView MobileDefaultView,
    DiaryColumnType ColumnType,
    int DefaultDurationMinutes,
    int SlotIntervalMinutes,
    string DayStartLocal,
    string DayEndLocal);

/// <summary>Booking rules of a template version, after any business overrides.</summary>
public sealed record BookingRules(
    int MinNoticeMinutes,
    int MaxAdvanceDays,
    int CancellationNoticeMinutes,
    InitialAppointmentStatus DefaultInitialStatus,
    InitialAppointmentStatus PublicInitialStatus,
    bool AllowDoubleBookingByStaff);

/// <summary>One capability as the template declares it. Parameters are the declared values only (no defaults).</summary>
public sealed record TemplateCapability(string Code, bool IsEnabled, JsonObject Parameters);

public sealed record TemplateResourceType(string Key, bool IsPooled, int DefaultCapacity);

public sealed record TemplateServiceRequirement(RequirementKind Kind, string? ResourceTypeKey, int Quantity);

public sealed record TemplateService(
    string Key,
    int DurationMinutes,
    PricingMode PricingMode,
    decimal? Price,
    int PreparationMinutes,
    int CleanupMinutes,
    int Capacity,
    IReadOnlyList<TemplateServiceRequirement> Requirements);

public sealed record TemplateField(
    FieldEntity Entity,
    string Key,
    FieldDataType DataType,
    bool IsRequired,
    int? MaxLength,
    decimal? MinValue,
    decimal? MaxValue,
    bool CountsAsAttendees,
    bool ShowInDiary,
    bool ShowInPublicBooking,
    int SortOrder,
    IReadOnlyList<string> Options);

public sealed record TemplateStatus(string Code, string BaseStatus, string ColourKey);

/// <summary>
/// A template version as stored in the relational tables (TEMPLATE_SCHEMA §5). Published versions never change,
/// so a snapshot is cached for the life of the process.
/// </summary>
public sealed record TemplateSnapshot(
    int TemplateVersionId,
    string TemplateCode,
    int VersionNumber,
    string SchemaVersion,
    TemplateVersionStatus Status,
    string CategoryCode,
    DiarySettings Diary,
    BookingRules BookingRules,
    IReadOnlyList<TemplateCapability> Capabilities,
    IReadOnlyList<TemplateResourceType> ResourceTypes,
    IReadOnlyList<TemplateService> Services,
    IReadOnlyList<TemplateField> Fields,
    IReadOnlyList<TemplateStatus> Statuses,
    IReadOnlyList<PublicBookingStep> PublicBookingSteps,
    DisplaySection Display,
    IReadOnlyList<string> Overridable,
    TerminologySet Terminology,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Translations)
{
    /// <summary>Whether the template lets a business override <paramref name="path"/>.</summary>
    public bool AllowsOverride(string path) =>
        Overridable.Contains(path, StringComparer.Ordinal)
        || (path.StartsWith("terminology.", StringComparison.Ordinal) && Overridable.Contains("terminology.*", StringComparer.Ordinal));

    public string? Translate(string culture, string key) =>
        Translations.TryGetValue(culture, out var texts) && texts.TryGetValue(key, out var text) ? text : null;
}
