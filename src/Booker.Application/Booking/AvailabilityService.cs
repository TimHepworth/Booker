using Booker.Domain.Booking;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>A time a booking fits, with the staff and resources it would get.</summary>
public sealed record AvailableSlot(DateTime StartUtc, DateTime EndUtc, IReadOnlyList<int> StaffIds, IReadOnlyList<int> ResourceIds, decimal? PriceAmount);

/// <summary>
/// Finds the times a booking would fit (ARCHITECTURE §7.7). Reads the calendars once for the whole range and
/// plans the booking at each candidate start in memory, with exactly the rules used when booking, so a slot shown
/// is a slot that can be booked (until someone else takes it: the procedure's check decides).
/// </summary>
public sealed class AvailabilityService(IBookingConfigurationProvider configurations, BookingPlanner planner, TimeProvider clock)
{
    /// <summary>The longest search: about two months (public booking's default window is 60 days).</summary>
    public const int MaxDays = 62;

    public const int MaxSlots = 2000;

    /// <param name="request">
    /// The booking to fit; its StartUtc is ignored. With no attendees it is a probe made before the customer is known
    /// (public booking): times are found without an address or field answers, which the booking itself then checks.
    /// </param>
    /// <param name="fromLocalDate">First local date to search, in the location's (or business's) time zone.</param>
    /// <param name="toLocalDate">Last local date to search (inclusive).</param>
    public async Task<IReadOnlyList<AvailableSlot>> FindSlotsAsync(
        BookingRequest request, DateOnly fromLocalDate, DateOnly toLocalDate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (toLocalDate < fromLocalDate || toLocalDate.DayNumber - fromLocalDate.DayNumber >= MaxDays)
        {
            throw new DomainValidationException("Booking.RangeInvalid");
        }

        var configuration = await configurations.GetAsync(request.TenantId, cancellationToken).ConfigureAwait(false);
        var basis = await planner.PrepareAsync(request, configuration, cancellationToken, probe: request.Attendees.Count == 0).ConfigureAwait(false);
        var zone = BookingClock.Zone(basis.TimeZoneId);
        var rangeStart = BookingClock.ToUtc(fromLocalDate.ToDateTime(TimeOnly.MinValue), zone);
        var rangeEnd = BookingClock.ToUtc(toLocalDate.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
        var context = await planner.LoadCalendarsAsync(request.TenantId, basis, new TimeRange(rangeStart, rangeEnd), cancellationToken).ConfigureAwait(false);

        var now = clock.GetUtcNow().UtcDateTime;
        var step = Math.Max(5, configuration.SlotIntervalMinutes);
        var length = basis.Lines.Sum(l => l.DurationMinutes);
        var slots = new List<AvailableSlot>();
        var seen = new HashSet<DateTime>();

        for (var day = fromLocalDate; day <= toLocalDate; day = day.AddDays(1))
        {
            for (var minute = 0; minute < 1440; minute += step)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var startUtc = BookingClock.ToUtc(day.ToDateTime(TimeOnly.MinValue).AddMinutes(minute), zone);
                if (!seen.Add(startUtc) || (request.Source == BookingSource.Public && !FitsNotice(configuration, startUtc, now)))
                {
                    continue;
                }

                try
                {
                    var plan = BookingPlanner.PlanAt(request, basis, context, startUtc, configuration.StaffInitialStatus, null);
                    slots.Add(new AvailableSlot(startUtc, startUtc.AddMinutes(length),
                        [.. plan.Staff.Select(s => s.OwnerId).Distinct()], [.. plan.Resources.Select(r => r.OwnerId).Distinct()], plan.PriceAmount));
                    if (slots.Count >= MaxSlots)
                    {
                        return slots;
                    }
                }
                catch (DomainValidationException)
                {
                    // Does not fit at this time.
                }
            }
        }

        return slots;
    }

    private static bool FitsNotice(BookingConfiguration configuration, DateTime startUtc, DateTime now) =>
        startUtc >= now.AddMinutes(configuration.MinNoticeMinutes) && startUtc <= now.AddDays(configuration.MaxAdvanceDays);
}
