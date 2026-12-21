using Booker.Domain.Configuration;

namespace Booker.Domain.Management;

/// <summary>Working time or a break within it.</summary>
public enum IntervalKind
{
    Working,
    Break,
}

/// <summary>A weekly interval in local wall-clock time. <see cref="DayOfWeek"/> is ISO: 1 = Monday ... 7 = Sunday.</summary>
public sealed record WeeklyInterval(int DayOfWeek, TimeOnly Start, TimeOnly End, IntervalKind Kind = IntervalKind.Working)
{
    public bool IsValid => DayOfWeek is >= 1 and <= 7 && End > Start;

    /// <summary>ISO day number for a .NET <see cref="System.DayOfWeek"/> (Sunday = 7).</summary>
    public static int IsoDay(System.DayOfWeek day) => day == System.DayOfWeek.Sunday ? 7 : (int)day;
}

public sealed record PostalAddress(string Line1, string? Line2, string City, string? Region, string? PostalCode, string CountryCode);

public enum TimeOffKind
{
    Holiday,
    TimeOff,
    Sickness,
    Other,
}

public enum ContactKind
{
    Email,
    Phone,
    Mobile,
}

/// <summary>Shared rules for business-management records.</summary>
public static class ManagementRules
{
    public const int MaxPageSize = 200;

    public static bool IsPaletteKey(string? key) => key is not null && ConfigurationConstants.PaletteKeys.Contains(key);

    /// <summary>Whether the time zone id is known on this server (IANA ids on every platform with ICU).</summary>
    public static bool IsKnownTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    /// <summary>Converts a local wall-clock time in <paramref name="timeZoneId"/> to UTC. Times skipped by a clock change move forward.</summary>
    public static DateTime ToUtc(DateTime local, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddMinutes(15);
        }

        return TimeZoneInfo.ConvertTimeToUtc(unspecified, zone);
    }

    public static DateTime ToLocal(DateTime utc, string timeZoneId) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));

    /// <summary>Intervals of one kind on one day must not overlap.</summary>
    public static bool HaveOverlaps(IEnumerable<WeeklyInterval> intervals) =>
        intervals.GroupBy(i => (i.DayOfWeek, i.Kind))
            .Any(g => g.OrderBy(i => i.Start).Zip(g.OrderBy(i => i.Start).Skip(1)).Any(p => p.Second.Start < p.First.End));
}
