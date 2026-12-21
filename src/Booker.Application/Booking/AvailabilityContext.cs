using Booker.Domain.Booking;
using Booker.Domain.Management;

namespace Booker.Application.Booking;

public sealed record StaffCalendar(
    int StaffId, string Name, bool IsBookable, bool IsActive, int SortOrder,
    IReadOnlyList<WeeklyInterval> Week, IReadOnlyList<int> LocationIds, IReadOnlyList<TimeRange> TimeOff);

public sealed record ResourceCalendar(
    int ResourceId, string Name, int ResourceTypeId, int? LocationId, int Capacity, bool IsPooled, bool IsBookable, bool IsActive, int SortOrder,
    IReadOnlyList<WeeklyInterval> Week, IReadOnlyList<TimeRange> Closures);

public sealed record LocationCalendar(int LocationId, string TimeZoneId, bool IsActive, IReadOnlyList<WeeklyInterval> Week, IReadOnlyList<(DateOnly Start, DateOnly End)> Closures);

/// <summary>An allocation already held by an appointment.</summary>
public sealed record HeldAllocation(int OwnerId, long AppointmentId, int Quantity, TimeRange Block);

/// <summary>
/// The calendars of the candidate staff, resources and locations for a period, with what is already booked
/// (ARCHITECTURE §7.7). Answers "is this owner free and working for this span?" in memory, so slot searches need
/// one database round trip. Advisory: the procedure's conflict check is authoritative.
/// </summary>
public sealed class AvailabilityContext(
    IReadOnlyDictionary<int, StaffCalendar> staff,
    IReadOnlyDictionary<int, ResourceCalendar> resources,
    IReadOnlyDictionary<int, LocationCalendar> locations,
    IReadOnlyList<HeldAllocation> staffAllocations,
    IReadOnlyList<HeldAllocation> resourceAllocations)
{
    private readonly ILookup<int, HeldAllocation> staffHeld = staffAllocations.ToLookup(a => a.OwnerId);
    private readonly ILookup<int, HeldAllocation> resourceHeld = resourceAllocations.ToLookup(a => a.OwnerId);
    private readonly Dictionary<(char Kind, int Id, DateOnly Date, string Zone), RangeSet> workingCache = [];

    public IReadOnlyDictionary<int, StaffCalendar> Staff { get; } = staff;

    public IReadOnlyDictionary<int, ResourceCalendar> Resources { get; } = resources;

    public IReadOnlyDictionary<int, LocationCalendar> Locations { get; } = locations;

    /// <summary>Appointments to ignore (the one being moved).</summary>
    public long? ExcludeAppointmentId { get; set; }

    // ---------------------------------------------------------------- Staff

    /// <summary>Within working hours (not on a break) for the whole span, and not on time off.</summary>
    public bool StaffWorks(int staffId, TimeRange span, string timeZoneId)
    {
        if (!Staff.TryGetValue(staffId, out var calendar))
        {
            return false;
        }

        return !calendar.TimeOff.Any(t => t.Overlaps(span))
            && Working('S', staffId, calendar.Week, span, timeZoneId);
    }

    public bool StaffCanWorkAt(int staffId, int? locationId) =>
        locationId is null || !Staff.TryGetValue(staffId, out var calendar) || calendar.LocationIds.Count == 0 || calendar.LocationIds.Contains(locationId.Value);

    /// <summary>No other appointment holds the staff member during <paramref name="block"/>.</summary>
    public bool StaffFree(int staffId, TimeRange block, IEnumerable<PlannedAllocation> tentative) =>
        !staffHeld[staffId].Any(a => a.AppointmentId != ExcludeAppointmentId && a.Block.Overlaps(block))
        && !tentative.Any(t => t.OwnerId == staffId && t.Block.Overlaps(block));

    /// <summary>How many appointments the staff member already has around a time (used to share work out).</summary>
    public int StaffLoad(int staffId, TimeRange day) =>
        staffHeld[staffId].Count(a => a.AppointmentId != ExcludeAppointmentId && a.Block.Overlaps(day));

    // ---------------------------------------------------------------- Resources

    /// <summary>
    /// Available for the whole span: within its own weekly availability (or its location's opening hours when it
    /// has none; always when it has neither) and not closed.
    /// </summary>
    public bool ResourceAvailable(int resourceId, TimeRange span, string timeZoneId)
    {
        if (!Resources.TryGetValue(resourceId, out var calendar))
        {
            return false;
        }

        if (calendar.Closures.Any(c => c.Overlaps(span)))
        {
            return false;
        }

        if (calendar.Week.Count > 0)
        {
            return Working('R', resourceId, calendar.Week, span, timeZoneId);
        }

        return calendar.LocationId is not { } locationId || LocationOpen(locationId, span);
    }

    /// <summary>Units still free on the resource for the whole block (one for a resource that is not pooled).</summary>
    public int ResourceSpare(int resourceId, TimeRange block, IEnumerable<PlannedAllocation> tentative)
    {
        if (!Resources.TryGetValue(resourceId, out var calendar))
        {
            return 0;
        }

        var held = resourceHeld[resourceId]
            .Where(a => a.AppointmentId != ExcludeAppointmentId && a.Block.Overlaps(block))
            .Select(a => (a.Block, a.Quantity))
            .Concat(tentative.Where(t => t.OwnerId == resourceId && t.Block.Overlaps(block)).Select(t => (t.Block, t.Quantity)))
            .ToList();

        if (!calendar.IsPooled)
        {
            return held.Count == 0 ? 1 : 0;
        }

        // The busiest moment is always the start of the block or of an allocation inside it.
        var points = held.Select(h => h.Block.Start).Where(block.Contains).Append(block.Start);
        var peak = points.Max(p => held.Where(h => h.Block.Contains(p)).Sum(h => h.Quantity));
        return Math.Max(0, calendar.Capacity - peak);
    }

    // ---------------------------------------------------------------- Locations

    /// <summary>
    /// Open for the whole span in the location's own time zone: not on a closure date, and within opening hours
    /// when the location has any (a location with no hours set is not restricted).
    /// </summary>
    public bool LocationOpen(int locationId, TimeRange span)
    {
        if (!Locations.TryGetValue(locationId, out var calendar) || !calendar.IsActive)
        {
            return false;
        }

        var zone = BookingClock.Zone(calendar.TimeZoneId);
        var firstDay = DateOnly.FromDateTime(BookingClock.ToLocal(span.Start, zone));
        var lastDay = DateOnly.FromDateTime(BookingClock.ToLocal(span.End.AddTicks(-1), zone));
        if (calendar.Closures.Any(c => c.Start <= lastDay && c.End >= firstDay))
        {
            return false;
        }

        return calendar.Week.Count == 0 || Working('L', locationId, calendar.Week, span, calendar.TimeZoneId);
    }

    // ---------------------------------------------------------------- Working time

    private bool Working(char kind, int id, IReadOnlyList<WeeklyInterval> week, TimeRange span, string timeZoneId)
    {
        var zone = BookingClock.Zone(timeZoneId);
        var firstDay = DateOnly.FromDateTime(BookingClock.ToLocal(span.Start, zone)).AddDays(-1);
        var lastDay = DateOnly.FromDateTime(BookingClock.ToLocal(span.End, zone));

        // Working time of consecutive days joins up, so a span that crosses midnight between two working days fits.
        var set = new RangeSet();
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            foreach (var range in WorkingOn(kind, id, week, day, zone, timeZoneId).Ranges)
            {
                set.Add(range);
            }
        }

        return set.Covers(span);
    }

    private RangeSet WorkingOn(char kind, int id, IReadOnlyList<WeeklyInterval> week, DateOnly day, TimeZoneInfo zone, string zoneId)
    {
        if (workingCache.TryGetValue((kind, id, day, zoneId), out var cached))
        {
            return cached;
        }

        var isoDay = WeeklyInterval.IsoDay(day.DayOfWeek);
        var set = new RangeSet();
        foreach (var interval in week.Where(w => w.DayOfWeek == isoDay && w.Kind == IntervalKind.Working))
        {
            set.Add(BookingClock.ToUtcRange(day, interval.Start, interval.End, zone));
        }

        foreach (var interval in week.Where(w => w.DayOfWeek == isoDay && w.Kind == IntervalKind.Break))
        {
            set.Subtract(BookingClock.ToUtcRange(day, interval.Start, interval.End, zone));
        }

        workingCache[(kind, id, day, zoneId)] = set;
        return set;
    }
}
