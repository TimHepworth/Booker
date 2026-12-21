using System.Text.Json.Serialization;

namespace Booker.Web.Models;

/// <summary>The diary page: the client configuration (as JSON for the diary module) and the editor's custom fields.</summary>
public sealed class DiaryPageModel
{
    public required DiaryClientConfig Config { get; init; }

    public required CustomFieldsModel AppointmentFields { get; init; }
}

/// <summary>
/// Everything the generic diary module needs to draw one business's diary (ARCHITECTURE §14). It comes from the
/// resolved configuration: switching template changes this object, never the diary code.
/// </summary>
public sealed class DiaryClientConfig
{
    public required string DefaultView { get; init; }

    public required string MobileView { get; init; }

    /// <summary>Staff, Resource, Location or None.</summary>
    public required string ColumnType { get; init; }

    /// <summary>The column types this business can switch between in day view.</summary>
    public required IReadOnlyList<string> ColumnTypes { get; init; }

    public required int SlotMinutes { get; init; }

    public required int DefaultDurationMinutes { get; init; }

    public required int DayStartMinute { get; init; }

    public required int DayEndMinute { get; init; }

    public required string Culture { get; init; }

    /// <summary>0 = Sunday … 6 = Saturday.</summary>
    public required int FirstDayOfWeek { get; init; }

    public required string Today { get; init; }

    public required bool CanEdit { get; init; }

    public required bool UsesStaff { get; init; }

    public required bool UsesResources { get; init; }

    public required bool VariableDuration { get; init; }

    public required int DurationStepMinutes { get; init; }

    public required bool ShowBuffers { get; init; }

    public required IReadOnlyList<DiaryOption> Locations { get; init; }

    public required IReadOnlyList<DiaryServiceOption> Services { get; init; }

    public required IReadOnlyList<DiaryStatusOption> Statuses { get; init; }

    /// <summary>Allowed next statuses by status code.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Transitions { get; init; }

    /// <summary>The business's words: staff, staffPlural, resource, resourcePlural, customer, service, appointment, location.</summary>
    public required IReadOnlyDictionary<string, string> Terms { get; init; }
}

public sealed record DiaryOption(int Id, string Name);

public sealed record DiaryServiceOption(int Id, string Name, string ColourKey, int DurationMinutes);

public sealed record DiaryStatusOption(string Code, string Label, bool IsTerminal, bool IsCancellation);

/// <summary>The feed for the visible range, with local times as yyyy-MM-ddTHH:mm.</summary>
public sealed record DiaryFeedDto(
    string Start, int Days, string TimeZone, int? LocationId, string Now,
    IReadOnlyList<DiaryColumnDto> Staff, IReadOnlyList<DiaryColumnDto> Resources,
    IReadOnlyList<DiaryAppointmentDto> Appointments, IReadOnlyList<DiaryShadeDto> Unavailable);

public sealed record DiaryColumnDto(int Id, string Name, string Colour);

public sealed record DiaryAllocationDto(int Id, string Start, string End, string BlockStart, string BlockEnd);

public sealed record DiaryAppointmentDto(
    long Id, string Reference, string Start, string End, string Status, string StatusLabel, string? Title, string? Customer,
    int Places, int Capacity, int? ServiceId, string? Service, int ServiceCount, string Colour, string? Price, string RowVersion,
    IReadOnlyList<DiaryAllocationDto> Staff, IReadOnlyList<DiaryAllocationDto> Resources);

public sealed record DiaryShadeDto(string Kind, int Id, string Date, int From, int To);

/// <summary>One appointment as the editor shows it.</summary>
public sealed record DiaryAppointmentDetailsDto(
    long Id, string Reference, string RowVersion, string Date, string Time, int Duration, int? ServiceId, int ServiceCount,
    int? StaffId, int? ResourceId, int? LocationId, long? CustomerId, string? CustomerName, int AttendeeCount, string Status,
    string StatusLabel, IReadOnlyList<string> NextStatuses, string? Notes, string? Price, string? Deposit,
    IReadOnlyDictionary<string, string?> Fields);

public sealed record DiaryCustomerDto(long Id, string Name, string? Detail);

/// <summary>A refused diary request: a stable code and a message in the user's language.</summary>
public sealed record DiaryErrorDto(string Code, string Message);

public sealed record DiarySavedDto(long Id, string RowVersion, string? Message = null);

/// <summary>The editor's form, posted as form data.</summary>
public sealed class DiaryAppointmentForm
{
    public string? RowVersion { get; set; }

    public long? CustomerId { get; set; }

    public int? ServiceId { get; set; }

    public int? StaffId { get; set; }

    public int? ResourceId { get; set; }

    public int? LocationId { get; set; }

    public DateOnly? Date { get; set; }

    public TimeOnly? Time { get; set; }

    public int? Duration { get; set; }

    public string? Status { get; set; }

    public string? Notes { get; set; }

    public bool IgnoreWorkingHours { get; set; }

    [JsonIgnore]
    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>A drag, resize or keyboard move.</summary>
public sealed class DiaryMoveForm
{
    public string? RowVersion { get; set; }

    public DateOnly? Date { get; set; }

    public TimeOnly? Time { get; set; }

    public int? Duration { get; set; }

    /// <summary>Staff or Resource when the appointment moved to another column.</summary>
    public string? ColumnKind { get; set; }

    public int? FromColumn { get; set; }

    public int? ToColumn { get; set; }

    public int? LocationId { get; set; }

    public bool IgnoreWorkingHours { get; set; }
}
