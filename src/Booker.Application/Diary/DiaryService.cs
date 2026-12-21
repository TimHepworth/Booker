using Booker.Application.Booking;
using Booker.Application.Management;
using Booker.Application.Tenancy;
using Booker.Domain.Booking;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;

namespace Booker.Application.Diary;

/// <summary>
/// Reads the diary for a visible range and applies diary moves (spec §14, ARCHITECTURE §14). One generic diary
/// serves every business: which columns it shows and what it calls them come from the configuration in the web
/// layer, never from here. Times go out as local wall-clock times in the location's time zone, so the browser never
/// converts time zones; moves come back the same way and are converted with the engine's clock rules.
/// </summary>
public sealed class DiaryService(
    IDiaryRepository diary,
    IAvailabilityRepository availability,
    ILocationRepository locations,
    IStaffRepository staff,
    IResourceRepository resources,
    ITenantRepository tenants,
    IAppointmentRepository appointmentStore,
    AppointmentBookingService booking)
{
    public const int MaxDays = 42;

    public async Task<DiaryFeed> GetFeedAsync(DiaryQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Days is < 1 or > MaxDays)
        {
            throw new DomainValidationException("Booking.RangeInvalid");
        }

        var (location, zoneId) = await PlaceAsync(query.TenantId, query.LocationId, cancellationToken).ConfigureAwait(false);
        var zone = BookingClock.Zone(zoneId);
        var fromUtc = BookingClock.ToUtc(query.StartDate.ToDateTime(TimeOnly.MinValue), zone);
        var toUtc = BookingClock.ToUtc(query.StartDate.AddDays(query.Days).ToDateTime(TimeOnly.MinValue), zone);

        var staffList = (await staff.ListAsync(query.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            .Where(s => s.IsActive && s.IsBookable).ToList();
        var resourceList = (await resources.ListAsync(query.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            .Where(r => r.IsActive && r.IsBookable && (location is null || r.LocationId is null || r.LocationId == location.LocationId)).ToList();

        var context = await availability.GetContextAsync(query.TenantId, new TimeRange(fromUtc, toUtc),
            [.. staffList.Select(s => s.StaffId)], [.. resourceList.Select(r => r.ResourceId)], cancellationToken).ConfigureAwait(false);
        staffList = [.. staffList.Where(s => location is null || context.StaffCanWorkAt(s.StaffId, location.LocationId))];

        var rows = await diary.ListAsync(query.TenantId, fromUtc, toUtc, location?.LocationId, cancellationToken).ConfigureAwait(false);
        var staffHeld = rows.Staff.ToLookup(a => a.AppointmentId);
        var resourcesHeld = rows.Resources.ToLookup(a => a.AppointmentId);
        DateTime Local(DateTime utc) => BookingClock.ToLocal(utc, zone);
        DiaryAllocation Allocation(DiaryAllocationRow a) =>
            new(a.OwnerId, Local(a.StartUtc), Local(a.EndUtc), Local(a.BlockStartUtc), Local(a.BlockEndUtc));

        var appointments = rows.Appointments.Select(r => new DiaryAppointment(
            r.AppointmentId, r.BookingReference, r.LocationId, Local(r.StartUtc), Local(r.EndUtc), r.StatusCode, r.SubStatusCode, r.Capacity,
            r.PlacesTaken, r.PriceAmount, r.CurrencyCode, r.Title, r.CustomerName, r.ServiceId, r.ServiceName, r.ColourKey, r.ServiceCount,
            r.RowVersion, [.. staffHeld[r.AppointmentId].Select(Allocation)], [.. resourcesHeld[r.AppointmentId].Select(Allocation)])
        {
            Repeats = r.Repeats,
        }).ToList();

        var shades = new List<DiaryShade>();
        for (var day = query.StartDate; day < query.StartDate.AddDays(query.Days); day = day.AddDays(1))
        {
            var window = new TimeRange(BookingClock.ToUtc(day.ToDateTime(TimeOnly.MinValue), zone), BookingClock.ToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue), zone));
            foreach (var member in staffList)
            {
                if (context.Staff.TryGetValue(member.StaffId, out var calendar))
                {
                    var open = Weekly(calendar.Week, window, zone);
                    foreach (var off in calendar.TimeOff)
                    {
                        open.Subtract(off);
                    }

                    shades.AddRange(Shade(DiaryOwnerKind.Staff, member.StaffId, day, window, open, zone));
                }
            }

            foreach (var resource in resourceList)
            {
                if (context.Resources.TryGetValue(resource.ResourceId, out var calendar))
                {
                    var open = calendar.Week.Count > 0 ? Weekly(calendar.Week, window, zone)
                        : calendar.LocationId is { } own && context.Locations.TryGetValue(own, out var home) ? LocationTime(home, window)
                        : Whole(window);
                    foreach (var closure in calendar.Closures)
                    {
                        open.Subtract(closure);
                    }

                    shades.AddRange(Shade(DiaryOwnerKind.Resource, resource.ResourceId, day, window, open, zone));
                }
            }

            if (location is not null && context.Locations.TryGetValue(location.LocationId, out var place))
            {
                shades.AddRange(Shade(DiaryOwnerKind.Location, location.LocationId, day, window, LocationTime(place, window), zone));
            }
        }

        return new DiaryFeed(
            query.StartDate, query.Days, zoneId, location?.LocationId,
            [.. staffList.OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName, StringComparer.CurrentCulture)
                .Select(s => new DiaryColumn(s.StaffId, s.DisplayName, s.ColourKey, s.SortOrder))],
            [.. resourceList.OrderBy(r => r.SortOrder).ThenBy(r => r.Name, StringComparer.CurrentCulture)
                .Select(r => new DiaryColumn(r.ResourceId, r.Name, r.ColourKey, r.SortOrder))],
            appointments,
            shades);
    }

    /// <summary>
    /// Applies a drag, resize or keyboard move. The engine re-checks everything (working hours, conflicts, the row
    /// version); any refusal propagates so the diary can put the appointment back and say why.
    /// </summary>
    public async Task<byte[]> MoveAsync(DiaryMove move, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(move);
        var (_, zoneId) = await PlaceAsync(move.TenantId, move.LocationId, cancellationToken).ConfigureAwait(false);
        var startUtc = BookingClock.ToUtc(move.Date.ToDateTime(move.Time), zoneId);

        IReadOnlyList<int>? staffIds = null;
        IReadOnlyList<int>? resourceIds = null;
        if (move is { ColumnKind: { } kind, FromColumnId: { } from, ToColumnId: { } to } && from != to && kind != DiaryOwnerKind.Location)
        {
            var existing = await appointmentStore.GetAsync(move.TenantId, move.AppointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
            var held = (kind == DiaryOwnerKind.Staff ? existing.Staff : existing.Resources).Select(a => a.OwnerId).Distinct().ToList();
            if (!held.Contains(from))
            {
                throw new DomainValidationException("Booking.NotAllowed");
            }

            var replaced = held.Select(id => id == from ? to : id).Distinct().ToList();
            if (kind == DiaryOwnerKind.Staff)
            {
                staffIds = replaced;
            }
            else
            {
                resourceIds = replaced;
            }
        }

        return await booking.RescheduleAsync(move.TenantId, move.ActorUserId, move.AppointmentId, move.RowVersion, startUtc, move.DurationMinutes,
            BookingSource.Staff, move.IgnoreWorkingHours, staffIds, resourceIds, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The diary's location (the one asked for, else the first active one) and its time zone.</summary>
    public async Task<(Location? Location, string TimeZoneId)> PlaceAsync(int tenantId, int? locationId, CancellationToken cancellationToken = default)
    {
        var active = (await locations.ListAsync(tenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            .Where(l => l.IsActive).OrderBy(l => l.SortOrder).ThenBy(l => l.LocationId).ToList();
        var location = locationId is { } id ? active.FirstOrDefault(l => l.LocationId == id) ?? throw new NotFoundException() : active.FirstOrDefault();
        if (location is not null)
        {
            return (location, location.TimeZoneId);
        }

        var tenant = await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        return (null, tenant.TimeZoneId);
    }

    /// <summary>Converts a local date and time in the diary's time zone to UTC (the engine's DST rules).</summary>
    public static DateTime ToUtc(DateOnly date, TimeOnly time, string timeZoneId) => BookingClock.ToUtc(date.ToDateTime(time), timeZoneId);

    // ---------------------------------------------------------------- Shading

    private static RangeSet Whole(TimeRange window)
    {
        var set = new RangeSet();
        set.Add(window);
        return set;
    }

    /// <summary>Working time (minus breaks) from weekly hours within the window. Neighbouring days are included for overnight hours.</summary>
    private static RangeSet Weekly(IReadOnlyList<WeeklyInterval> week, TimeRange window, TimeZoneInfo zone)
    {
        var first = DateOnly.FromDateTime(BookingClock.ToLocal(window.Start, zone)).AddDays(-1);
        var last = DateOnly.FromDateTime(BookingClock.ToLocal(window.End, zone));
        var set = new RangeSet();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var iso = WeeklyInterval.IsoDay(day.DayOfWeek);
            foreach (var interval in week.Where(w => w.DayOfWeek == iso && w.Kind == IntervalKind.Working))
            {
                set.Add(BookingClock.ToUtcRange(day, interval.Start, interval.End, zone));
            }

            foreach (var interval in week.Where(w => w.DayOfWeek == iso && w.Kind == IntervalKind.Break))
            {
                set.Subtract(BookingClock.ToUtcRange(day, interval.Start, interval.End, zone));
            }
        }

        return set;
    }

    /// <summary>Opening time of a location: its hours (all day when it has none), nothing on a closure date.</summary>
    private static RangeSet LocationTime(LocationCalendar location, TimeRange window)
    {
        var zone = BookingClock.Zone(location.TimeZoneId);
        var set = !location.IsActive ? new RangeSet() : location.Week.Count == 0 ? Whole(window) : Weekly(location.Week, window, zone);
        var first = DateOnly.FromDateTime(BookingClock.ToLocal(window.Start, zone)).AddDays(-1);
        var last = DateOnly.FromDateTime(BookingClock.ToLocal(window.End, zone));
        foreach (var (start, end) in location.Closures.Where(c => c.Start <= last && c.End >= first))
        {
            set.Subtract(new TimeRange(BookingClock.ToUtc(start.ToDateTime(TimeOnly.MinValue), zone), BookingClock.ToUtc(end.AddDays(1).ToDateTime(TimeOnly.MinValue), zone)));
        }

        return set;
    }

    /// <summary>The parts of the window not in <paramref name="open"/>, as local minutes of <paramref name="day"/>.</summary>
    private static IEnumerable<DiaryShade> Shade(DiaryOwnerKind kind, int ownerId, DateOnly day, TimeRange window, RangeSet open, TimeZoneInfo zone)
    {
        var closed = Whole(window);
        foreach (var range in open.Ranges)
        {
            closed.Subtract(range);
        }

        var midnight = day.ToDateTime(TimeOnly.MinValue);
        foreach (var range in closed.Ranges)
        {
            var start = Minute(BookingClock.ToLocal(range.Start, zone) - midnight);
            var end = range.End >= window.End ? 1440 : Minute(BookingClock.ToLocal(range.End, zone) - midnight);
            if (end > start)
            {
                yield return new DiaryShade(kind, ownerId, day, start, end);
            }
        }
    }

    private static int Minute(TimeSpan offset) => Math.Clamp((int)Math.Round(offset.TotalMinutes), 0, 1440);
}
