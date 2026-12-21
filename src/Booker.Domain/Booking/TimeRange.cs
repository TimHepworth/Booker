namespace Booker.Domain.Booking;

/// <summary>A half-open instant range [Start, End) in UTC.</summary>
public readonly record struct TimeRange(DateTime Start, DateTime End)
{
    public TimeSpan Duration => End - Start;

    public bool IsEmpty => End <= Start;

    public bool Overlaps(TimeRange other) => Start < other.End && other.Start < End;

    public bool Contains(TimeRange other) => Start <= other.Start && other.End <= End;

    public bool Contains(DateTime instant) => Start <= instant && instant < End;

    public static TimeRange FromMinutes(DateTime start, int minutes) => new(start, start.AddMinutes(minutes));
}

/// <summary>A set of non-overlapping ranges, kept sorted. Used to build working time from hours and breaks.</summary>
public sealed class RangeSet
{
    private readonly List<TimeRange> ranges = [];

    public IReadOnlyList<TimeRange> Ranges => ranges;

    public void Add(TimeRange range)
    {
        if (range.IsEmpty)
        {
            return;
        }

        var start = range.Start;
        var end = range.End;
        ranges.RemoveAll(r =>
        {
            if (r.Start > end || r.End < start)
            {
                return false;
            }

            start = r.Start < start ? r.Start : start;
            end = r.End > end ? r.End : end;
            return true;
        });
        ranges.Add(new TimeRange(start, end));
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    public void Subtract(TimeRange cut)
    {
        if (cut.IsEmpty)
        {
            return;
        }

        var result = new List<TimeRange>(ranges.Count + 1);
        foreach (var r in ranges)
        {
            if (!r.Overlaps(cut))
            {
                result.Add(r);
                continue;
            }

            if (r.Start < cut.Start)
            {
                result.Add(new TimeRange(r.Start, cut.Start));
            }

            if (cut.End < r.End)
            {
                result.Add(new TimeRange(cut.End, r.End));
            }
        }

        ranges.Clear();
        ranges.AddRange(result);
    }

    /// <summary>Whether one range of the set covers all of <paramref name="range"/>.</summary>
    public bool Covers(TimeRange range) => ranges.Any(r => r.Contains(range));
}
