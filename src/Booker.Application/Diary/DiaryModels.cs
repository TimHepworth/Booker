namespace Booker.Application.Diary;

/// <summary>What the diary asks for: whole local days in one location's time zone.</summary>
public sealed record DiaryQuery(int TenantId, DateOnly StartDate, int Days, int? LocationId = null);

/// <summary>A diary column: a staff member, a resource or a location.</summary>
public sealed record DiaryColumn(int Id, string Name, string ColourKey, int SortOrder);

/// <summary>A held span of one staff member or resource, in the diary's local time; the block adds the buffers.</summary>
public sealed record DiaryAllocation(int OwnerId, DateTime Start, DateTime End, DateTime BlockStart, DateTime BlockEnd);

/// <summary>An appointment as the diary draws it. Times are local wall-clock times in the diary's time zone.</summary>
public sealed record DiaryAppointment(
    long AppointmentId,
    string BookingReference,
    int? LocationId,
    DateTime Start,
    DateTime End,
    string StatusCode,
    string? SubStatusCode,
    int Capacity,
    int PlacesTaken,
    decimal? PriceAmount,
    string CurrencyCode,
    string? Title,
    string? CustomerName,
    int? ServiceId,
    string? ServiceName,
    string ColourKey,
    int ServiceCount,
    byte[] RowVersion,
    IReadOnlyList<DiaryAllocation> Staff,
    IReadOnlyList<DiaryAllocation> Resources)
{
    /// <summary>The appointment is an occurrence of a recurring series.</summary>
    public bool Repeats { get; init; }
}

public enum DiaryOwnerKind
{
    Staff,
    Resource,
    Location,
}

/// <summary>
/// Time the diary shades on one local date: the owner is not working, is on time off, is closed, or (for a
/// location) is shut. Minutes count from local midnight, 0–1440.
/// </summary>
public sealed record DiaryShade(DiaryOwnerKind OwnerKind, int OwnerId, DateOnly Date, int StartMinute, int EndMinute);

/// <summary>Everything one diary page needs for its visible range, in one response.</summary>
public sealed record DiaryFeed(
    DateOnly StartDate,
    int Days,
    string TimeZoneId,
    int? LocationId,
    IReadOnlyList<DiaryColumn> Staff,
    IReadOnlyList<DiaryColumn> Resources,
    IReadOnlyList<DiaryAppointment> Appointments,
    IReadOnlyList<DiaryShade> Unavailable);

/// <summary>A row of KB_SP_Appointment_ListForDiary, in UTC.</summary>
public sealed record DiaryRow(
    long AppointmentId, string BookingReference, int? LocationId, DateTime StartUtc, DateTime EndUtc, string StatusCode, string? SubStatusCode,
    int Capacity, int PlacesTaken, decimal? PriceAmount, string CurrencyCode, string? Title, string? CustomerName, int? ServiceId,
    string? ServiceName, string ColourKey, int ServiceCount, byte[] RowVersion)
{
    public bool Repeats { get; init; }
}

/// <summary>An allocation row of KB_SP_Appointment_ListForDiary, in UTC.</summary>
public sealed record DiaryAllocationRow(long AppointmentId, int OwnerId, DateTime StartUtc, DateTime EndUtc, DateTime BlockStartUtc, DateTime BlockEndUtc);

public sealed record DiaryRows(IReadOnlyList<DiaryRow> Appointments, IReadOnlyList<DiaryAllocationRow> Staff, IReadOnlyList<DiaryAllocationRow> Resources);

/// <summary>
/// A drag, a resize or a keyboard move from the diary: a new local start (and length), and optionally a new column.
/// </summary>
public sealed record DiaryMove(
    int TenantId,
    long? ActorUserId,
    long AppointmentId,
    byte[] RowVersion,
    DateOnly Date,
    TimeOnly Time,
    int? DurationMinutes = null,
    DiaryOwnerKind? ColumnKind = null,
    int? FromColumnId = null,
    int? ToColumnId = null,
    int? LocationId = null,
    bool IgnoreWorkingHours = false);

public interface IDiaryRepository
{
    Task<DiaryRows> ListAsync(int tenantId, DateTime fromUtc, DateTime toUtc, int? locationId, CancellationToken cancellationToken = default);
}
