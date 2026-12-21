namespace Booker.Application.Dashboard;

/// <summary>The dashboard's counters (spec §33), all counted from the business's own appointments.</summary>
public sealed record DashboardCounters(
    int TodayCount,
    int TodayRemaining,
    int TodayCompleted,
    int UpcomingCount,
    int PendingCount,
    int CancelledToday,
    int CancelledLast7Days,
    int BookedLast7Days);

public sealed record DashboardAppointment(
    long AppointmentId,
    string BookingReference,
    DateTime StartUtc,
    DateTime EndUtc,
    string StatusCode,
    string? Title,
    string Source,
    string? CustomerName,
    string? ServiceName,
    string? StaffNames,
    int PlacesTaken,
    int Capacity);

public sealed record PendingConfirmation(
    long AppointmentId,
    string BookingReference,
    DateTime StartUtc,
    DateTime EndUtc,
    string Source,
    string? Title,
    byte[] RowVersion,
    string? CustomerName,
    string? ServiceName);

public sealed record DashboardActivity(
    long HistoryId,
    long AppointmentId,
    string? FromStatusCode,
    string ToStatusCode,
    DateTime ChangedUtc,
    string BookingReference,
    DateTime StartUtc,
    string Source,
    string? CustomerName);

public sealed record DashboardStaffRow(int StaffId, string DisplayName, bool IsBookable);

public sealed record DashboardAvailabilityRow(int StaffId, TimeOnly StartLocal, TimeOnly EndLocal, string Kind);

public sealed record DashboardInterval(int StaffId, DateTime StartUtc, DateTime EndUtc);

public sealed record DashboardStaffBooking(int StaffId, long AppointmentId, DateTime StartUtc, DateTime EndUtc);

/// <summary>The raw rows of KB_SP_Dashboard_GetSummary.</summary>
public sealed record DashboardData(
    DashboardCounters Counters,
    IReadOnlyList<DashboardAppointment> Today,
    IReadOnlyList<PendingConfirmation> Pending,
    IReadOnlyList<DashboardStaffRow> Staff,
    IReadOnlyList<DashboardAvailabilityRow> Availability,
    IReadOnlyList<DashboardInterval> TimeOff,
    IReadOnlyList<DashboardStaffBooking> Bookings,
    IReadOnlyList<DashboardActivity> Activity);

/// <summary>One staff member working today: scheduled minutes (weekly hours less breaks and time off) and booked minutes.</summary>
public sealed record StaffToday(int StaffId, string DisplayName, int WorkingMinutes, int BookedMinutes, int AppointmentCount, bool HasTimeOff)
{
    /// <summary>Booked share of the working time, as a whole percentage; null when the person has no working time.</summary>
    public int? UtilisationPercent => WorkingMinutes > 0 ? (int)Math.Round(100.0 * Math.Min(BookedMinutes, WorkingMinutes) / WorkingMinutes) : null;
}

/// <summary>The business dashboard (spec §33).</summary>
public sealed record DashboardSummary(
    DateOnly LocalDate,
    DashboardCounters Counters,
    IReadOnlyList<DashboardAppointment> Today,
    IReadOnlyList<PendingConfirmation> Pending,
    IReadOnlyList<StaffToday> StaffWorkingToday,
    IReadOnlyList<DashboardActivity> Activity)
{
    public int WorkingMinutes => StaffWorkingToday.Sum(s => s.WorkingMinutes);

    public int BookedMinutes => StaffWorkingToday.Sum(s => Math.Min(s.BookedMinutes, s.WorkingMinutes));

    /// <summary>Booked share of today's staff working time; null when nobody is scheduled to work.</summary>
    public int? UtilisationPercent => WorkingMinutes > 0 ? (int)Math.Round(100.0 * BookedMinutes / WorkingMinutes) : null;
}

public interface IDashboardRepository
{
    Task<DashboardData> GetAsync(int tenantId, DateTime dayStartUtc, DateTime dayEndUtc, DateTime nowUtc, int isoDayOfWeek, CancellationToken cancellationToken = default);
}
