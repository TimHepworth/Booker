using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;

namespace Booker.UnitTests;

/// <summary>
/// Phase 4 engine rules that need no database: time zones across clock changes, requirement offsets and buffers,
/// allocation, pricing and validation.
/// </summary>
public sealed class BookingEngineUnitTests
{
    internal const string London = "Europe/London";

    // ------------------------------------------------------------------ Time zones (ARCHITECTURE §7.8)

    [Theory]
    [InlineData("Europe/London", "2027-03-28T01:30", "2027-03-28T01:00")] // skipped: moves to 02:00 BST
    [InlineData("Europe/London", "2027-10-31T01:30", "2027-10-31T00:30")] // happens twice: first (BST) occurrence
    [InlineData("Europe/Paris", "2027-03-28T02:30", "2027-03-28T01:00")]  // skipped: moves to 03:00 CEST
    [InlineData("Europe/Paris", "2027-10-31T02:30", "2027-10-31T00:30")]  // happens twice: first (CEST) occurrence
    [InlineData("Europe/Paris", "2027-07-01T18:00", "2027-07-01T16:00")]
    [InlineData("Europe/London", "2027-01-15T18:00", "2027-01-15T18:00")]
    public void Local_times_convert_to_utc_with_the_documented_clock_change_rules(string zone, string local, string utc)
    {
        var result = BookingClock.ToUtc(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture), zone);
        Assert.Equal(DateTime.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void Working_hours_on_a_clock_change_day_stay_at_local_wall_clock_times()
    {
        var staff = Calendar(1, week: [new WeeklyInterval(7, new TimeOnly(9, 0), new TimeOnly(17, 0))]);
        var context = Context([staff]);

        // Sunday 28 March 2027, London: 09:00 BST is 08:00 UTC.
        Assert.True(context.StaffWorks(1, new TimeRange(Utc("2027-03-28T08:00"), Utc("2027-03-28T16:00")), London));
        Assert.False(context.StaffWorks(1, new TimeRange(Utc("2027-03-28T07:30"), Utc("2027-03-28T08:30")), London));

        // Sunday 31 October 2027: 09:00 GMT is 09:00 UTC.
        Assert.False(context.StaffWorks(1, new TimeRange(Utc("2027-10-31T08:00"), Utc("2027-10-31T09:00")), London));
        Assert.True(context.StaffWorks(1, new TimeRange(Utc("2027-10-31T09:00"), Utc("2027-10-31T17:00")), London));
    }

    [Fact]
    public void An_appointment_can_cross_midnight_between_two_working_days()
    {
        var night = Calendar(1, week: [new WeeklyInterval(1, new TimeOnly(20, 0), TimeOnly.MinValue), new WeeklyInterval(2, TimeOnly.MinValue, new TimeOnly(4, 0))]);
        var context = Context([night]);

        // Monday 22:00 to Tuesday 02:00 London (BST) in summer.
        Assert.True(context.StaffWorks(1, new TimeRange(Utc("2027-06-07T21:00"), Utc("2027-06-08T01:00")), London));
        Assert.False(context.StaffWorks(1, new TimeRange(Utc("2027-06-08T02:00"), Utc("2027-06-08T04:00")), London));
    }

    // ------------------------------------------------------------------ Requirements and allocation

    [Fact]
    public void A_service_with_a_processing_gap_keeps_one_stylist_and_frees_them_during_the_gap()
    {
        // Colour: 90 minutes; the stylist works 0–30 and 70–90, the colour develops in between.
        var colour = Svc(1, "Colour", 90, staff: [1, 2], requirements:
            [new ServiceRequirement(RequirementKind.Staff, null, 1, 0, 30), new ServiceRequirement(RequirementKind.Staff, null, 1, 70, 20)]);
        var trim = Svc(2, "Trim", 30, staff: [1]);
        var configuration = Config();
        var start = Utc("2027-06-07T09:00");

        var (_, requirements) = BookingRequirementBuilder.Build(configuration, start, [new PlanLine(colour, 90)]);
        Assert.Equal([new TimeRange(start, start.AddMinutes(30)), new TimeRange(start.AddMinutes(70), start.AddMinutes(90))], requirements.Select(r => r.Span));

        var context = Context([Calendar(1), Calendar(2)]);
        var plan = BookingPlanner.PlanAt(Request(start, 1), Basis(configuration, [new PlanLine(colour, 90)], staffIds: [1, 2]), context, start, "Confirmed", null);
        Assert.Equal(2, plan.Staff.Count);
        Assert.Single(plan.Staff.Select(s => s.OwnerId).Distinct());

        // While the colour develops, the same stylist can do a trim for someone else.
        var busy = Context([Calendar(1), Calendar(2)], staffHeld: [.. plan.Staff.Select(s => new HeldAllocation(s.OwnerId, 1, 1, s.Block))]);
        var trimPlan = BookingPlanner.PlanAt(Request(start.AddMinutes(35), 2, staff: [1]), Basis(configuration, [new PlanLine(trim, 30)], staffIds: [1]),
            busy, start.AddMinutes(35), "Confirmed", null);
        Assert.Equal(1, trimPlan.Staff.Single().OwnerId);
    }

    [Fact]
    public void Buffers_and_travel_widen_the_blocked_time_but_not_the_appointment()
    {
        var service = Svc(1, "Repair", 60, preparation: 10, cleanup: 15, staff: [1], requirements:
            [new ServiceRequirement(RequirementKind.Staff, null, 1), new ServiceRequirement(RequirementKind.Resource, 5, 1)]);
        var start = Utc("2027-06-07T10:00");

        var (_, requirements) = BookingRequirementBuilder.Build(Config(buffers: true, travel: 30, resources: AllocationMode.Required), start, [new PlanLine(service, 60)]);
        var staff = requirements.Single(r => r.Kind == RequirementKind.Staff);
        var resource = requirements.Single(r => r.Kind == RequirementKind.Resource);
        Assert.Equal(new TimeRange(start, start.AddMinutes(60)), staff.Span);
        Assert.Equal(new TimeRange(start.AddMinutes(-40), start.AddMinutes(105)), staff.Block);
        Assert.Equal(new TimeRange(start.AddMinutes(-10), start.AddMinutes(75)), resource.Block);

        var (_, withoutBuffers) = BookingRequirementBuilder.Build(Config(), start, [new PlanLine(service, 60)]);
        Assert.Equal(new TimeRange(start, start.AddMinutes(60)), Assert.Single(withoutBuffers).Block);
    }

    [Fact]
    public void A_pooled_resource_counts_units_and_an_exclusive_one_allows_one_booking()
    {
        var start = Utc("2027-06-07T10:00");
        var block = new TimeRange(start, start.AddHours(1));
        var pool = ResourceCalendarOf(1, typeId: 9, capacity: 3, pooled: true);
        var room = ResourceCalendarOf(2, typeId: 8, capacity: 10, pooled: false);
        var context = Context([], [pool, room], resourceHeld: [new HeldAllocation(1, 50, 2, block), new HeldAllocation(2, 51, 1, new TimeRange(start.AddHours(1), start.AddHours(2)))]);

        Assert.Equal(1, context.ResourceSpare(1, block, []));
        Assert.Equal(0, context.ResourceSpare(1, block, [new PlannedAllocation(1, 1, 1, block, block)]));
        Assert.Equal(1, context.ResourceSpare(2, block, []));
        Assert.Equal(0, context.ResourceSpare(2, new TimeRange(start.AddMinutes(30), start.AddMinutes(90)), []));
    }

    [Fact]
    public void Named_staff_must_provide_the_service_and_be_free()
    {
        var service = Svc(1, "Cut", 30, staff: [1]);
        var start = Utc("2027-06-07T10:00");
        var basis = Basis(Config(), [new PlanLine(service, 30)], staffIds: [1, 2]);

        var notQualified = Assert.Throws<DomainValidationException>(() =>
            BookingPlanner.PlanAt(Request(start, 1, staff: [2]), basis, Context([Calendar(1), Calendar(2)]), start, "Confirmed", null));
        Assert.Equal("Booking.StaffNotQualified", notQualified.ReasonCode);

        var offToday = Context([Calendar(1, timeOff: [new TimeRange(start.AddHours(-1), start.AddHours(3))]), Calendar(2)]);
        var unavailable = Assert.Throws<DomainValidationException>(() =>
            BookingPlanner.PlanAt(Request(start, 1, staff: [1]), basis, offToday, start, "Confirmed", null));
        Assert.Equal("Booking.StaffUnavailable", unavailable.ReasonCode);
    }

    // ------------------------------------------------------------------ Pricing

    [Theory]
    [InlineData(60, true, 1)]
    [InlineData(61, true, 2)]
    [InlineData(150, true, 3)]
    [InlineData(90, false, 1.5)]
    public void Time_based_prices_use_whole_or_part_units(int minutes, bool roundUp, double units)
    {
        Assert.Equal((decimal)units, BookingPricingService.Units(Config() with { PricingRoundsUp = roundUp }, minutes));
    }

    [Fact]
    public void A_room_rate_beats_a_staff_rate_which_beats_the_service_price()
    {
        var service = Svc(1, "Hire", 120, PricingMode.PerHour, price: 10m, staff: [1]) with
        {
            StaffOptions = [new ServiceStaffOption(1, 12m)],
            ResourceOptions = [new ServiceResourceOption(7, 25m), new ServiceResourceOption(8, null)],
        };
        var lines = new[] { new PlanLine(service, 120) };
        var planned = new[] { new PlannedService(1, 1, "Hire", 0, 120, 0, 0, PricingMode.PerHour, null) };
        var span = new TimeRange(Utc("2027-06-07T10:00"), Utc("2027-06-07T12:00"));
        var staff = new[] { new PlannedAllocation(1, 1, 1, span, span) };

        Assert.Equal(50m, BookingPricingService.Price(Config(), lines, planned, staff, [new PlannedAllocation(7, 1, 1, span, span)]).Total);
        Assert.Equal(24m, BookingPricingService.Price(Config(), lines, planned, staff, [new PlannedAllocation(8, 1, 1, span, span)]).Total);
        Assert.Equal(20m, BookingPricingService.Price(Config(), lines, planned, [], []).Total);

        var free = new[] { planned[0] with { PricingMode = PricingMode.Free } };
        Assert.Null(BookingPricingService.Price(Config(), lines, free, staff, []).Total);
    }

    [Theory]
    [InlineData("None", null, 0)]
    [InlineData("Fixed", 20, 20)]
    [InlineData("Fixed", 500, 80)]
    [InlineData("Percent", 25, 20)]
    [InlineData("Full", null, 80)]
    public void Deposits_follow_the_configured_mode_and_never_exceed_the_price(string mode, int? value, int expected)
    {
        Assert.Equal(expected, BookingPricingService.Deposit(Config() with { DepositMode = mode, DepositValue = value }, 80m));
    }

    // ------------------------------------------------------------------ Rules

    [Fact]
    public void Customers_respect_notice_and_advance_limits_but_staff_do_not()
    {
        var configuration = Config() with { MinNoticeMinutes = 120, MaxAdvanceDays = 30 };
        var now = Utc("2027-06-07T09:00");

        Assert.Equal("Booking.TooSoon", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateTiming(BookingSource.Public, now.AddMinutes(60), now, configuration)).ReasonCode);
        Assert.Equal("Booking.TooFarAhead", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateTiming(BookingSource.Public, now.AddDays(31), now, configuration)).ReasonCode);
        BookingRulesService.ValidateTiming(BookingSource.Public, now.AddHours(3), now, configuration);
        BookingRulesService.ValidateTiming(BookingSource.Staff, now.AddMinutes(-30), now, configuration);
    }

    [Fact]
    public void Durations_follow_variable_duration_settings()
    {
        var service = Svc(1, "Lesson", 60).Service;
        var variable = Config() with { VariableDuration = true, MinDurationMinutes = 60, MaxDurationMinutes = 180, DurationStepMinutes = 30 };

        Assert.Equal(90, BookingRulesService.Duration(variable, service, 90, BookingSource.Staff));
        Assert.Throws<DomainValidationException>(() => BookingRulesService.Duration(variable, service, 75, BookingSource.Staff));
        Assert.Throws<DomainValidationException>(() => BookingRulesService.Duration(variable, service, 90, BookingSource.Public));
        Assert.Equal(90, BookingRulesService.Duration(variable with { CustomerSelectsDuration = true }, service, 90, BookingSource.Public));
        Assert.Equal(65, BookingRulesService.Duration(Config(), service, 65, BookingSource.Staff));
        Assert.Throws<DomainValidationException>(() => BookingRulesService.Duration(Config(), service, 65, BookingSource.Public));
    }

    [Fact]
    public void Capacity_needs_group_sessions_and_places_must_fit()
    {
        var lines = new[] { new PlanLine(Svc(1, "Class", 60, capacity: 12), 60) };
        var group = Config() with { GroupSessions = true, MaxGroupCapacity = 20 };

        Assert.Equal(12, BookingRulesService.Capacity(group, null, lines, []));
        Assert.Equal("Booking.CapacityInvalid", Assert.Throws<DomainValidationException>(() => BookingRulesService.Capacity(Config(), 5, lines, [])).ReasonCode);
        Assert.Equal("Booking.CapacityInvalid", Assert.Throws<DomainValidationException>(() => BookingRulesService.Capacity(group, 25, lines, [])).ReasonCode);
        Assert.Equal("Booking.TooManyPlaces", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.Capacity(group, 2, lines, [new BookingAttendee(1, Places: 2), new BookingAttendee(2)])).ReasonCode);
        Assert.Equal("Booking.CustomerRequired", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.Capacity(Config(), null, lines, [])).ReasonCode);
    }

    [Fact]
    public void A_probe_for_times_needs_no_customer_but_keeps_every_other_capacity_rule()
    {
        // Online booking looks for times before the customer has given their details (ADR-062).
        var lines = new[] { new PlanLine(Svc(1, "Cut", 45), 45) };
        Assert.Equal(1, BookingRulesService.Capacity(Config(), null, lines, [], probe: true));
        Assert.Equal("Booking.CapacityInvalid", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.Capacity(Config(), 5, lines, [], probe: true)).ReasonCode);
    }

    [Fact]
    public void Recipients_and_places_are_checked_per_attendee()
    {
        var recipients = Config() with { UsesRecipients = true, RecipientRequired = true };
        Assert.Equal("Booking.RecipientRequired", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateAttendees([new BookingAttendee(1)], recipients, isStaff: true)).ReasonCode);
        BookingRulesService.ValidateAttendees([new BookingAttendee(1, 5)], recipients, isStaff: true);
        Assert.Equal("Booking.RecipientsNotUsed", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateAttendees([new BookingAttendee(1, 5)], Config(), isStaff: true)).ReasonCode);
        Assert.Equal("Booking.PlacesInvalid", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateAttendees([new BookingAttendee(1, Places: 2)], Config(), isStaff: false)).ReasonCode);
    }

    [Fact]
    public void An_attendee_count_field_is_validated_and_returned()
    {
        var musicians = Field(1, FieldDataType.Number, required: true, min: 1, max: 20, countsAsAttendees: true);
        var band = Field(2, FieldDataType.Text, maxLength: 10);

        Assert.Equal(5, BookingRulesService.ValidateFields([musicians, band], [new CustomFieldValue(1, Number: 5)], BookingSource.Public));
        Assert.Equal("Booking.FieldRequired", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateFields([musicians], [], BookingSource.Public)).ReasonCode);
        Assert.Equal("Booking.FieldInvalid", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateFields([musicians], [new CustomFieldValue(1, Number: 25)], BookingSource.Public)).ReasonCode);
        Assert.Equal("Booking.FieldInvalid", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateFields([musicians, band], [new CustomFieldValue(1, Number: 2), new CustomFieldValue(2, Text: "A very long band name")], BookingSource.Staff)).ReasonCode);
        Assert.Equal("Booking.FieldInvalid", Assert.Throws<DomainValidationException>(() =>
            BookingRulesService.ValidateFields([band], [new CustomFieldValue(99, Text: "x")], BookingSource.Staff)).ReasonCode);
    }

    [Fact]
    public void Sub_statuses_must_belong_to_the_status()
    {
        var configuration = Config() with { SubStatuses = new Dictionary<string, string> { ["AwaitingParts"] = "InProgress" } };
        BookingRulesService.ValidateSubStatus(configuration, "InProgress", "AwaitingParts");
        BookingRulesService.ValidateSubStatus(configuration, "Confirmed", null);
        Assert.Throws<DomainValidationException>(() => BookingRulesService.ValidateSubStatus(configuration, "Confirmed", "AwaitingParts"));
        Assert.Throws<DomainValidationException>(() => BookingRulesService.ValidateSubStatus(configuration, "InProgress", "Unknown"));
    }

    [Fact]
    public void Booking_errors_from_the_database_become_typed_exceptions()
    {
        var conflict = Assert.IsType<BookingConflictException>(SqlErrorTranslatorAccess.Translate(51001, "Staff.42"));
        Assert.Equal(("Staff", 42), (conflict.OwnerKind, conflict.OwnerId));
        var capacity = Assert.IsType<CapacityExceededException>(SqlErrorTranslatorAccess.Translate(51002, "Appointment.Places"));
        Assert.Equal("Appointment", capacity.OwnerKind);
        var transition = Assert.IsType<InvalidStatusTransitionException>(SqlErrorTranslatorAccess.Translate(51003, "Cancelled.Confirmed"));
        Assert.Equal(("Cancelled", "Confirmed"), (transition.From, transition.To));
        Assert.IsType<ReservationExpiredException>(SqlErrorTranslatorAccess.Translate(51004, "Booking.ReservationExpired"));
    }

    [Fact]
    public void Configuration_is_read_from_capabilities_only()
    {
        var statuses = new AppointmentStatusCatalogue(
            [new AppointmentStatusBehaviour("Confirmed", true, false, false, false, 20), new AppointmentStatusBehaviour("Cancelled", false, true, true, false, 60)],
            [("Confirmed", "Cancelled")]);
        Assert.True(statuses.CanTransition("Confirmed", "Cancelled"));
        Assert.False(statuses.CanTransition("Cancelled", "Confirmed"));
        Assert.False(statuses.Find("Cancelled")!.BlocksCapacity);

        var basic = BookingConfiguration.Basic(London, "GBP");
        Assert.Equal(AllocationMode.Required, basic.StaffMode);
        Assert.Equal(AllocationMode.None, basic.ResourceMode);
        Assert.False(basic.GroupSessions);
    }

    // ------------------------------------------------------------------ Helpers (shared with the freeze review)

    internal static DateTime Utc(string value) =>
        DateTime.SpecifyKind(DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

    internal static BookingConfiguration Config(bool buffers = false, int travel = 0, AllocationMode resources = AllocationMode.None) =>
        BookingConfiguration.Basic(London, "GBP") with { UsesBuffers = buffers, TravelMinutes = travel, ResourceMode = resources };

    internal static ServiceDetails Svc(
        int id, string name, int minutes, PricingMode mode = PricingMode.Fixed, decimal? price = 40m, int preparation = 0, int cleanup = 0, int capacity = 1,
        IReadOnlyList<int>? staff = null, IReadOnlyList<ServiceRequirement>? requirements = null) =>
        new(new Service(id, Guid.NewGuid(), null, null, name, null, minutes, mode, mode == PricingMode.Free ? null : price, "GBP", preparation, cleanup, capacity,
            "blue", true, true, 0, null, staff?.Count ?? 0, new byte[8]),
            requirements ?? [new ServiceRequirement(RequirementKind.Staff, null, 1)],
            staff ?? []);

    internal static StaffCalendar Calendar(int id, IReadOnlyList<WeeklyInterval>? week = null, IReadOnlyList<TimeRange>? timeOff = null, IReadOnlyList<int>? locations = null) =>
        new(id, "Staff " + id, true, true, id, week ?? EveryDay(6, 22), locations ?? [], timeOff ?? []);

    internal static ResourceCalendar ResourceCalendarOf(int id, int typeId, int capacity, bool pooled, int? locationId = null) =>
        new(id, "Resource " + id, typeId, locationId, capacity, pooled, true, true, id, EveryDay(6, 22), []);

    internal static Resource ResourceOf(ResourceCalendar calendar) =>
        new(calendar.ResourceId, Guid.NewGuid(), calendar.ResourceTypeId, "Type" + calendar.ResourceTypeId, null, calendar.LocationId, calendar.Name,
            calendar.Capacity, "teal", true, true, calendar.SortOrder, new byte[8]);

    internal static IReadOnlyList<WeeklyInterval> EveryDay(int from, int to) =>
        [.. Enumerable.Range(1, 7).Select(d => new WeeklyInterval(d, new TimeOnly(from, 0), new TimeOnly(to, 0)))];

    internal static AvailabilityContext Context(
        IReadOnlyList<StaffCalendar> staff, IReadOnlyList<ResourceCalendar>? resources = null,
        IReadOnlyList<HeldAllocation>? staffHeld = null, IReadOnlyList<HeldAllocation>? resourceHeld = null) =>
        new(staff.ToDictionary(s => s.StaffId), (resources ?? []).ToDictionary(r => r.ResourceId),
            new Dictionary<int, LocationCalendar>(), staffHeld ?? [], resourceHeld ?? []);

    internal static BookingBasis Basis(
        BookingConfiguration configuration, IReadOnlyList<PlanLine> lines, IReadOnlyList<int>? staffIds = null, IReadOnlyList<ResourceCalendar>? resources = null,
        int capacity = 1, int? attendeeCount = null) =>
        new(configuration, lines, [.. (resources ?? []).Select(ResourceOf)], null, London, null, capacity, attendeeCount, staffIds ?? [],
            [.. (resources ?? []).Select(r => r.ResourceId)]);

    internal static BookingRequest Request(DateTime start, int serviceId, IReadOnlyList<int>? staff = null, IReadOnlyList<int>? resources = null) => new()
    {
        TenantId = 1,
        ActorUserId = 1,
        StartUtc = start,
        Services = [new BookingServiceLine(serviceId)],
        Attendees = [new BookingAttendee(1)],
        StaffIds = staff ?? [],
        ResourceIds = resources ?? [],
    };

    private static CustomFieldDefinition Field(int id, FieldDataType type, bool required = false, decimal? min = null, decimal? max = null,
        bool countsAsAttendees = false, int? maxLength = null) =>
        new(id, FieldEntity.Appointment, "Field" + id, type, required, maxLength, min, max, countsAsAttendees, true, true, 0, true, null, new byte[8],
            new Dictionary<string, string>(), []);

    private static class SqlErrorTranslatorAccess
    {
        public static Exception Translate(int number, string message) =>
            SqlErrorTranslator.Translate(number, message, new InvalidOperationException(), new StoredProcedure("dbo.KB_SP_Appointment_Create"));
    }
}
