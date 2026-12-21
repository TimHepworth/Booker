namespace Booker.Domain.Booking;

/// <summary>
/// Local wall-clock time to UTC and back for IANA time zones (ARCHITECTURE §7.8). A local time skipped when the
/// clocks go forward moves to the first valid instant after the gap; a local time that happens twice when the
/// clocks go back means the first (daylight) occurrence.
/// </summary>
public static class BookingClock
{
    public static TimeZoneInfo Zone(string timeZoneId) => TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    public static DateTime ToUtc(DateTime local, string timeZoneId) => ToUtc(local, Zone(timeZoneId));

    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(unspecified))
        {
            // Inside the spring-forward gap: the first valid local minute after it is the moment the clocks changed.
            var probe = unspecified;
            while (zone.IsInvalidTime(probe))
            {
                probe = probe.AddMinutes(1);
            }

            return DateTime.SpecifyKind(probe - zone.GetUtcOffset(probe), DateTimeKind.Utc);
        }

        if (zone.IsAmbiguousTime(unspecified))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(unspecified);
            var daylight = offsets.Max();
            return DateTime.SpecifyKind(unspecified - daylight, DateTimeKind.Utc);
        }

        return TimeZoneInfo.ConvertTimeToUtc(unspecified, zone);
    }

    public static DateTime ToLocal(DateTime utc, string timeZoneId) => ToLocal(utc, Zone(timeZoneId));

    public static DateTime ToLocal(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    /// <summary>The UTC range of a local time span on a local date (the end may be on the next day, or 24:00).</summary>
    public static TimeRange ToUtcRange(DateOnly date, TimeOnly start, TimeOnly end, TimeZoneInfo zone)
    {
        var localStart = date.ToDateTime(start);
        var localEnd = end == TimeOnly.MinValue || end <= start ? date.AddDays(1).ToDateTime(end) : date.ToDateTime(end);
        return new TimeRange(ToUtc(localStart, zone), ToUtc(localEnd, zone));
    }
}
