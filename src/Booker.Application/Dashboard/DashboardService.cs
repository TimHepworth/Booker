using Booker.Domain.Management;

namespace Booker.Application.Dashboard;

/// <summary>
/// Builds the business dashboard (spec §33) from real data only. The business's local day is worked out from its
/// time zone, so "today" is right across daylight-saving changes; staff utilisation compares the booked service time
/// with the weekly working hours for today less breaks and time off.
/// </summary>
public sealed class DashboardService(IDashboardRepository repository, TimeProvider clock)
{
    public async Task<DashboardSummary> GetAsync(int tenantId, string timeZoneId, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var localToday = DateOnly.FromDateTime(ManagementRules.ToLocal(now, timeZoneId));
        var dayStart = ManagementRules.ToUtc(localToday.ToDateTime(TimeOnly.MinValue), timeZoneId);
        var dayEnd = ManagementRules.ToUtc(localToday.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZoneId);
        var isoDay = localToday.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)localToday.DayOfWeek;

        var data = await repository.GetAsync(tenantId, dayStart, dayEnd, now, isoDay, cancellationToken).ConfigureAwait(false);
        return new DashboardSummary(localToday, data.Counters, data.Today, data.Pending,
            StaffToday(data, localToday, timeZoneId, dayStart, dayEnd), data.Activity);
    }

    /// <summary>Staff with working time today, or with bookings today, in the business's staff order.</summary>
    public static IReadOnlyList<StaffToday> StaffToday(DashboardData data, DateOnly localDay, string timeZoneId, DateTime dayStartUtc, DateTime dayEndUtc)
    {
        ArgumentNullException.ThrowIfNull(data);
        var result = new List<StaffToday>();
        foreach (var staff in data.Staff)
        {
            var working = Intervals(data.Availability.Where(a => a.StaffId == staff.StaffId && a.Kind == "Working"), localDay, timeZoneId);
            var breaks = Intervals(data.Availability.Where(a => a.StaffId == staff.StaffId && a.Kind == "Break"), localDay, timeZoneId);
            var off = data.TimeOff.Where(t => t.StaffId == staff.StaffId)
                .Select(t => (Start: Max(t.StartUtc, dayStartUtc), End: Min(t.EndUtc, dayEndUtc))).ToList();
            var available = Subtract(Subtract(working, breaks), off);
            var bookings = data.Bookings.Where(b => b.StaffId == staff.StaffId).ToList();
            var booked = Merge(bookings.Select(b => (Start: Max(b.StartUtc, dayStartUtc), End: Min(b.EndUtc, dayEndUtc))));
            var workingMinutes = Minutes(available);
            if (workingMinutes == 0 && bookings.Count == 0)
            {
                continue;
            }

            result.Add(new StaffToday(staff.StaffId, staff.DisplayName, workingMinutes, Minutes(booked),
                bookings.Select(b => b.AppointmentId).Distinct().Count(), off.Count > 0));
        }

        return result;
    }

    private static List<(DateTime Start, DateTime End)> Intervals(IEnumerable<DashboardAvailabilityRow> rows, DateOnly day, string timeZoneId) =>
        Merge(rows.Select(r => (Start: ManagementRules.ToUtc(day.ToDateTime(r.StartLocal), timeZoneId), End: ManagementRules.ToUtc(day.ToDateTime(r.EndLocal), timeZoneId))));

    private static List<(DateTime Start, DateTime End)> Merge(IEnumerable<(DateTime Start, DateTime End)> intervals)
    {
        var merged = new List<(DateTime Start, DateTime End)>();
        foreach (var (start, end) in intervals.Where(i => i.End > i.Start).OrderBy(i => i.Start))
        {
            if (merged.Count > 0 && start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Max(merged[^1].End, end));
            }
            else
            {
                merged.Add((start, end));
            }
        }

        return merged;
    }

    private static List<(DateTime Start, DateTime End)> Subtract(List<(DateTime Start, DateTime End)> from, IEnumerable<(DateTime Start, DateTime End)> remove)
    {
        var current = from;
        foreach (var (rs, re) in Merge(remove))
        {
            var next = new List<(DateTime Start, DateTime End)>();
            foreach (var (s, e) in current)
            {
                if (re <= s || rs >= e)
                {
                    next.Add((s, e));
                    continue;
                }

                if (rs > s)
                {
                    next.Add((s, rs));
                }

                if (re < e)
                {
                    next.Add((re, e));
                }
            }

            current = next;
        }

        return current;
    }

    private static int Minutes(IEnumerable<(DateTime Start, DateTime End)> intervals) => (int)intervals.Sum(i => (i.End - i.Start).TotalMinutes);

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
