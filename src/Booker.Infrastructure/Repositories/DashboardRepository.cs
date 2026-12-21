using Booker.Application.Dashboard;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

/// <summary>The business dashboard (spec §33): one stored procedure, eight result sets.</summary>
public sealed class DashboardRepository(IDatabaseExecutor db) : IDashboardRepository
{
    public Task<DashboardData> GetAsync(int tenantId, DateTime dayStartUtc, DateTime dayEndUtc, DateTime nowUtc, int isoDayOfWeek, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Dashboard.GetSummary, async (reader, ct) =>
        {
            var counters = await reader.ReadSingleOrDefaultAsync(r => new DashboardCounters(
                r.GetInt32("TodayCount"), r.GetInt32("TodayRemaining"), r.GetInt32("TodayCompleted"), r.GetInt32("UpcomingCount"),
                r.GetInt32("PendingCount"), r.GetInt32("CancelledToday"), r.GetInt32("CancelledLast7Days"), r.GetInt32("BookedLast7Days")), ct).ConfigureAwait(false);
            var today = await reader.ReadAsync(r => new DashboardAppointment(
                r.GetInt64("AppointmentId"), r.GetString("BookingReference"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"),
                r.GetString("StatusCode"), r.GetNullableString("Title"), r.GetString("Source"), r.GetNullableString("CustomerName"),
                r.GetNullableString("ServiceName"), r.GetNullableString("StaffNames"), r.GetInt32("PlacesTaken"), r.GetInt16("Capacity")), ct).ConfigureAwait(false);
            var pending = await reader.ReadAsync(r => new PendingConfirmation(
                r.GetInt64("AppointmentId"), r.GetString("BookingReference"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"),
                r.GetString("Source"), r.GetNullableString("Title"), r.GetBytes("RowVersion"), r.GetNullableString("CustomerName"),
                r.GetNullableString("ServiceName")), ct).ConfigureAwait(false);
            var staff = await reader.ReadAsync(r => new DashboardStaffRow(r.GetInt32("StaffId"), r.GetString("DisplayName"), r.GetBoolean("IsBookable")), ct).ConfigureAwait(false);
            var availability = await reader.ReadAsync(r => new DashboardAvailabilityRow(
                r.GetInt32("StaffId"), r.GetTimeOnly("StartLocal"), r.GetTimeOnly("EndLocal"), r.GetString("Kind")), ct).ConfigureAwait(false);
            var timeOff = await reader.ReadAsync(r => new DashboardInterval(r.GetInt32("StaffId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc")), ct).ConfigureAwait(false);
            var bookings = await reader.ReadAsync(r => new DashboardStaffBooking(
                r.GetInt32("StaffId"), r.GetInt64("AppointmentId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc")), ct).ConfigureAwait(false);
            var activity = await reader.ReadAsync(r => new DashboardActivity(
                r.GetInt64("AppointmentStatusHistoryId"), r.GetInt64("AppointmentId"), r.GetNullableString("FromStatusCode"), r.GetString("ToStatusCode"),
                r.GetUtcDateTime("ChangedUtc"), r.GetString("BookingReference"), r.GetUtcDateTime("StartUtc"), r.GetString("Source"),
                r.GetNullableString("CustomerName")), ct).ConfigureAwait(false);
            return new DashboardData(counters!, today, pending, staff, availability, timeOff, bookings, activity);
        }, new ParameterBuilder().Int("@TenantId", tenantId).DateTime2("@DayStartUtc", dayStartUtc).DateTime2("@DayEndUtc", dayEndUtc)
            .DateTime2("@NowUtc", nowUtc).TinyInt("@IsoDayOfWeek", (byte)isoDayOfWeek), cancellationToken);
}
