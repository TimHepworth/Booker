using Booker.Application.Booking;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Booking;
using static Booker.UnitTests.BookingEngineUnitTests;

namespace Booker.UnitTests;

/// <summary>
/// Phase 6 rules that need no database: recurrence patterns in local wall-clock time (across the clock changes in
/// London and Paris), and services that run one after another or side by side.
/// </summary>
public sealed class AdvancedBookingUnitTests
{
    private static RecurrencePattern Weekly(DateOnly start, TimeOnly time, int count, int? mask = null, int interval = 1, DateOnly? end = null) =>
        new(RecurrenceFrequency.Weekly, interval, start, time, mask, null, end, count);

    // ------------------------------------------------------------------ Recurrence across clock changes

    [Theory]
    [InlineData("Europe/London", 17, 18)] // BST (UTC+1) → GMT (UTC+0)
    [InlineData("Europe/Paris", 16, 17)]  // CEST (UTC+2) → CET (UTC+1)
    public void A_weekly_series_stays_at_18_00_local_when_the_clocks_go_back(string zone, int utcHourBefore, int utcHourAfter)
    {
        // Mondays from 14 October 2030; the clocks go back on Sunday 27 October in both zones.
        var pattern = Weekly(new DateOnly(2030, 10, 14), new TimeOnly(18, 0), 4);
        var dates = pattern.Dates().Select(d => d.Date).ToList();
        Assert.Equal([new DateOnly(2030, 10, 14), new DateOnly(2030, 10, 21), new DateOnly(2030, 10, 28), new DateOnly(2030, 11, 4)], dates);

        var starts = dates.Select(d => pattern.StartUtc(d, zone)).ToList();
        Assert.Equal([utcHourBefore, utcHourBefore, utcHourAfter, utcHourAfter], starts.Select(s => s.Hour));
        Assert.All(starts, s => Assert.Equal(DateTimeKind.Utc, s.Kind));
        Assert.All(starts, s => Assert.Equal(new TimeOnly(18, 0), TimeOnly.FromDateTime(BookingClock.ToLocal(s, zone))));
    }

    [Theory]
    [InlineData("Europe/London", 18, 17)] // GMT → BST on 31 March 2030
    [InlineData("Europe/Paris", 17, 16)]  // CET → CEST on 31 March 2030
    public void A_weekly_series_stays_at_18_00_local_when_the_clocks_go_forward(string zone, int utcHourBefore, int utcHourAfter)
    {
        var pattern = Weekly(new DateOnly(2030, 3, 25), new TimeOnly(18, 0), 2);
        var starts = pattern.Dates().Select(d => pattern.StartUtc(d.Date, zone)).ToList();
        Assert.Equal([utcHourBefore, utcHourAfter], starts.Select(s => s.Hour));
    }

    [Fact]
    public void A_daily_series_at_a_time_that_does_not_exist_on_the_change_day_moves_forward_that_day_only()
    {
        // 01:30 London does not exist on 31 March 2030: that occurrence starts at 02:00 BST (01:00 UTC).
        var pattern = new RecurrencePattern(RecurrenceFrequency.Daily, 1, new DateOnly(2030, 3, 30), new TimeOnly(1, 30), null, null, null, 3);
        var starts = pattern.Dates().Select(d => pattern.StartUtc(d.Date, "Europe/London")).ToList();
        Assert.Equal(
            [new DateTime(2030, 3, 30, 1, 30, 0, DateTimeKind.Utc), new DateTime(2030, 3, 31, 1, 0, 0, DateTimeKind.Utc), new DateTime(2030, 4, 1, 0, 30, 0, DateTimeKind.Utc)],
            starts);
    }

    // ------------------------------------------------------------------ Pattern rules

    [Fact]
    public void Weekly_patterns_use_the_chosen_days_and_fortnightly_skips_every_other_week()
    {
        var monday = new DateOnly(2030, 6, 3);
        var mondayAndThursday = RecurrencePattern.WeekdayBit(DayOfWeek.Monday) | RecurrencePattern.WeekdayBit(DayOfWeek.Thursday);
        Assert.Equal(9, mondayAndThursday);
        Assert.Equal([monday, monday.AddDays(3), monday.AddDays(7), monday.AddDays(10)], Weekly(monday, new TimeOnly(9, 0), 4, mondayAndThursday).Dates().Select(d => d.Date));

        var fortnightly = new RecurrencePattern(RecurrenceFrequency.Fortnightly, 1, monday, new TimeOnly(9, 0), null, null, null, 3);
        Assert.Equal([monday, monday.AddDays(14), monday.AddDays(28)], fortnightly.Dates().Select(d => d.Date));
    }

    [Fact]
    public void Monthly_on_the_31st_passes_over_shorter_months_without_counting_them()
    {
        var pattern = new RecurrencePattern(RecurrenceFrequency.Monthly, 1, new DateOnly(2030, 1, 31), new TimeOnly(10, 0), null, null, null, 4);
        Assert.Equal([new DateOnly(2030, 1, 31), new DateOnly(2030, 3, 31), new DateOnly(2030, 5, 31), new DateOnly(2030, 7, 31)], pattern.Dates().Select(d => d.Date));
        Assert.Equal([1, 2, 3, 4], pattern.Dates().Select(d => d.Index));
    }

    [Fact]
    public void An_end_date_or_count_bounds_the_series_and_between_reads_a_window()
    {
        var monday = new DateOnly(2030, 6, 3);
        var pattern = Weekly(monday, new TimeOnly(9, 0), 52, end: monday.AddDays(21));
        Assert.Equal(4, pattern.Dates().Count());
        Assert.Equal([3, 4], pattern.Between(monday.AddDays(10), monday.AddDays(30)).Select(d => d.Index));
        Assert.Equal(52, Weekly(monday, new TimeOnly(9, 0), 52).Dates().Count());
    }

    [Theory]
    [InlineData(RecurrenceFrequency.Weekly, 0, null, null, 5, "Recurrence.IntervalInvalid")]
    [InlineData(RecurrenceFrequency.Weekly, 1, null, null, 0, "Recurrence.CountInvalid")]
    [InlineData(RecurrenceFrequency.Daily, 1, 3, null, 5, "Recurrence.WeekdaysInvalid")]
    [InlineData(RecurrenceFrequency.Weekly, 1, 128, null, 5, "Recurrence.WeekdaysInvalid")]
    [InlineData(RecurrenceFrequency.Weekly, 1, null, 12, 5, "Recurrence.DayOfMonthInvalid")]
    [InlineData(RecurrenceFrequency.Monthly, 1, null, 32, 5, "Recurrence.DayOfMonthInvalid")]
    [InlineData(RecurrenceFrequency.Monthly, 2, null, 15, 5, null)]
    public void Invalid_patterns_are_reported_with_a_reason_code(RecurrenceFrequency frequency, int interval, int? mask, int? day, int count, string? expected)
    {
        var pattern = new RecurrencePattern(frequency, interval, new DateOnly(2030, 6, 3), new TimeOnly(9, 0), mask, day, null, count);
        Assert.Equal(expected, pattern.Problem());
    }

    [Fact]
    public void An_end_before_the_start_is_refused()
    {
        var pattern = Weekly(new DateOnly(2030, 6, 3), new TimeOnly(9, 0), 5, end: new DateOnly(2030, 6, 2));
        Assert.Equal("Recurrence.EndInvalid", pattern.Problem());
    }

    // ------------------------------------------------------------------ Multiple services

    [Fact]
    public void Services_run_back_to_back_by_default_and_side_by_side_when_configured()
    {
        var wash = Svc(1, "Wash", 30, staff: [1]);
        var nails = Svc(2, "Nails", 45, staff: [1]);
        var start = Utc("2030-06-03T09:00");
        IReadOnlyList<PlanLine> lines = [new PlanLine(wash, 30), new PlanLine(nails, 45)];

        var sequential = Config();
        var (services, requirements) = BookingRequirementBuilder.Build(sequential, start, lines);
        Assert.Equal([0, 30], services.Select(s => s.StartOffsetMinutes));
        Assert.Equal(start.AddMinutes(30), requirements.Single(r => r.SequenceNo == 2).Span.Start);
        Assert.Equal(75, BookingRequirementBuilder.LengthMinutes(sequential, lines));

        var parallel = Config() with { ServicesSequential = false };
        var (parallelServices, parallelRequirements) = BookingRequirementBuilder.Build(parallel, start, lines);
        Assert.Equal([0, 0], parallelServices.Select(s => s.StartOffsetMinutes));
        Assert.All(parallelRequirements, r => Assert.Equal(start, r.Span.Start));
        Assert.Equal(45, BookingRequirementBuilder.LengthMinutes(parallel, lines));
    }

    [Fact]
    public void A_parallel_booking_ends_with_its_longest_service()
    {
        var wash = Svc(1, "Wash", 30, staff: [1]);
        var nails = Svc(2, "Nails", 45, staff: [1]);
        var start = Utc("2030-06-03T09:00");
        IReadOnlyList<PlanLine> lines = [new PlanLine(wash, 30), new PlanLine(nails, 45)];
        var configuration = Config() with { MaxServicesPerBooking = 2, ServicesSequential = false };
        var request = Request(start, 1) with { Services = [new BookingServiceLine(1), new BookingServiceLine(2)] };

        var plan = BookingPlanner.PlanAt(request, Basis(configuration, lines, [1]), Context([Calendar(1)]), start, "Confirmed", null);
        Assert.Equal(start.AddMinutes(45), plan.EndUtc);
        Assert.All(plan.Services, s => Assert.Equal(0, s.StartOffsetMinutes));
    }

    // ------------------------------------------------------------------ Resource combinations

    private const int Table = 20;

    [Fact]
    public void A_party_too_big_for_any_free_table_gets_a_combination_only_when_combinations_are_on()
    {
        var dinner = Svc(1, "Dinner", 90, requirements: [new ServiceRequirement(RequirementKind.Resource, Table, 1)]);
        var tables = new[] { ResourceCalendarOf(1, Table, 4, false), ResourceCalendarOf(2, Table, 4, false), ResourceCalendarOf(3, Table, 6, false) };
        var start = Utc("2030-06-03T18:00");
        var off = Config(resources: AllocationMode.Required) with { StaffMode = AllocationMode.None };
        var on = off with { AllowResourceCombinations = true };
        IReadOnlyList<ResourceCombination> combinations = [new ResourceCombination(7, Table, "Tables 1 and 2", true, 0, [1, 2], new byte[8])];
        BookingBasis BasisFor(BookingConfiguration c, int party) =>
            Basis(c, [new PlanLine(dinner, 90)], [], tables, attendeeCount: party) with { Combinations = combinations };
        var free = Context([], tables);
        var bigTableTaken = Context([], tables, resourceHeld: [new HeldAllocation(3, 99, 1, new TimeRange(start, start.AddHours(2)))]);

        // A single table that fits is always preferred.
        Assert.Equal([3], BookingPlanner.PlanAt(Request(start, 1), BasisFor(on, 6), free, start, "Confirmed", null).Resources.Select(r => r.OwnerId));

        // The six-seat table is taken: with combinations on, tables 1 and 2 together seat the party of six.
        var combined = BookingPlanner.PlanAt(Request(start, 1), BasisFor(on, 6), bigTableTaken, start, "Confirmed", null);
        Assert.Equal([1, 2], combined.Resources.Select(r => r.OwnerId));

        // Off: the same request is refused, and a party bigger than the combination is refused either way.
        Assert.Throws<DomainValidationException>(() => BookingPlanner.PlanAt(Request(start, 1), BasisFor(off, 6), bigTableTaken, start, "Confirmed", null));
        Assert.Throws<DomainValidationException>(() => BookingPlanner.PlanAt(Request(start, 1), BasisFor(on, 9), bigTableTaken, start, "Confirmed", null));

        // A party of four still takes one small table rather than a combination.
        Assert.Single(BookingPlanner.PlanAt(Request(start, 1), BasisFor(on, 4), bigTableTaken, start, "Confirmed", null).Resources);
    }
}
