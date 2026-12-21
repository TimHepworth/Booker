namespace Booker.Domain.Booking;

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Fortnightly,
    Monthly,
}

/// <summary>
/// A repeating pattern in local wall-clock time (ARCHITECTURE §7.9): the dates it falls on are worked out in the
/// business's calendar and each one is turned into UTC on its own, so "every Tuesday at 18:00" stays at 18:00 when
/// the clocks change. Pure and bounded: it never produces more than <see cref="Count"/> dates.
/// </summary>
/// <param name="Interval">Every n days, weeks or months. Fortnightly is weekly with the interval doubled.</param>
/// <param name="WeekdayMask">Weekly and fortnightly: the days of the week (Monday = 1, Tuesday = 2, … Sunday = 64).
/// Null means the start date's weekday.</param>
/// <param name="DayOfMonth">Monthly: the day of the month (null = the start date's). A month without that day
/// (31 February) is passed over, as in RFC 5545, and does not count.</param>
/// <param name="Count">The most occurrences the pattern produces, counted from the start.</param>
public sealed record RecurrencePattern(
    RecurrenceFrequency Frequency,
    int Interval,
    DateOnly StartDate,
    TimeOnly StartTime,
    int? WeekdayMask,
    int? DayOfMonth,
    DateOnly? EndDate,
    int Count)
{
    public const int AllWeekdays = 127;

    /// <summary>The weekday bit for a date (Monday = 1 … Sunday = 64).</summary>
    public static int WeekdayBit(DayOfWeek day) => 1 << (((int)day + 6) % 7);

    /// <summary>Checks the pattern; returns a reason code ("Recurrence.*") or null when it is valid.</summary>
    public string? Problem()
    {
        if (Interval is < 1 or > 52)
        {
            return "Recurrence.IntervalInvalid";
        }

        if (Count < 1)
        {
            return "Recurrence.CountInvalid";
        }

        if (EndDate is { } end && end < StartDate)
        {
            return "Recurrence.EndInvalid";
        }

        if (WeekdayMask is { } mask && (mask is < 1 or > AllWeekdays || Frequency is RecurrenceFrequency.Daily or RecurrenceFrequency.Monthly))
        {
            return "Recurrence.WeekdaysInvalid";
        }

        if (DayOfMonth is { } day && (day is < 1 or > 31 || Frequency != RecurrenceFrequency.Monthly))
        {
            return "Recurrence.DayOfMonthInvalid";
        }

        return null;
    }

    /// <summary>Every date of the pattern in order, with its position in the series (1, 2, 3…).</summary>
    public IEnumerable<(int Index, DateOnly Date)> Dates()
    {
        var index = 0;
        foreach (var date in Candidates())
        {
            if (EndDate is { } end && date > end)
            {
                yield break;
            }

            index++;
            yield return (index, date);
            if (index >= Count)
            {
                yield break;
            }
        }
    }

    /// <summary>The dates of the pattern from <paramref name="from"/> to <paramref name="to"/> inclusive.</summary>
    public IEnumerable<(int Index, DateOnly Date)> Between(DateOnly from, DateOnly to) =>
        Dates().SkipWhile(d => d.Date < from).TakeWhile(d => d.Date <= to);

    /// <summary>The UTC start of the occurrence on a local date (skipped times move forward; repeated times use the first).</summary>
    public DateTime StartUtc(DateOnly date, string timeZoneId) => BookingClock.ToUtc(date.ToDateTime(StartTime), timeZoneId);

    private IEnumerable<DateOnly> Candidates()
    {
        // A generous bound on how far the walk goes, so a pattern that matches nothing still ends.
        var limit = StartDate.AddYears(20);
        switch (Frequency)
        {
            case RecurrenceFrequency.Daily:
                for (var date = StartDate; date <= limit; date = date.AddDays(Interval))
                {
                    yield return date;
                }

                break;

            case RecurrenceFrequency.Weekly:
            case RecurrenceFrequency.Fortnightly:
                var step = Interval * (Frequency == RecurrenceFrequency.Fortnightly ? 2 : 1) * 7;
                var mask = WeekdayMask ?? WeekdayBit(StartDate.DayOfWeek);
                var monday = StartDate.AddDays(-(((int)StartDate.DayOfWeek + 6) % 7));
                for (var week = monday; week <= limit; week = week.AddDays(step))
                {
                    for (var offset = 0; offset < 7; offset++)
                    {
                        var date = week.AddDays(offset);
                        if (date >= StartDate && (mask & (1 << offset)) != 0)
                        {
                            yield return date;
                        }
                    }
                }

                break;

            case RecurrenceFrequency.Monthly:
                var dayOfMonth = DayOfMonth ?? StartDate.Day;
                var first = new DateOnly(StartDate.Year, StartDate.Month, 1);
                for (var month = first; month <= limit; month = month.AddMonths(Interval))
                {
                    if (dayOfMonth > DateTime.DaysInMonth(month.Year, month.Month))
                    {
                        continue;
                    }

                    var date = new DateOnly(month.Year, month.Month, dayOfMonth);
                    if (date >= StartDate)
                    {
                        yield return date;
                    }
                }

                break;
        }
    }
}
