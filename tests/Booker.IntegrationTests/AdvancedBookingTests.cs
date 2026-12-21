using Booker.Application.Booking;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 6, advanced booking, through the real procedures: recurrence (across the clock change, conflicts, "this and
/// following", the horizon job), group capacity under concurrency, waiting lists, session packages under concurrency,
/// attendance, linked appointments, service areas and resource combinations. Every capability is exercised both on
/// and off by changing only the configuration the engine is given.
/// </summary>
public sealed class AdvancedBookingTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    private static readonly BookingConfiguration Plain = BookingConfiguration.Basic("Europe/London", "GBP");

    private static readonly BookingConfiguration Repeating = Plain with
    {
        Recurrence = true,
        RecurrenceFrequencies = ["Weekly", "Fortnightly", "Monthly", "Daily"],
        MaxOccurrences = 52,
        RecurrenceHorizonWeeks = 12,
    };

    private static readonly BookingConfiguration Classes = Plain with
    {
        GroupSessions = true,
        DefaultGroupCapacity = 2,
        MaxGroupCapacity = 20,
        WaitingList = true,
        WaitingListAutoOffer = true,
        WaitingListOfferMinutes = 60,
        AttendanceStatuses = ["Attended", "Absent"],
        SessionPackages = true,
    };

    /// <summary>A clock showing the given UTC time, so the horizon falls around the test's dates in 2030.</summary>
    private static ShiftedClock ClockAt(DateTime utc) => new(utc - DateTime.UtcNow);

    /// <summary>The Phase 6 services in one scope, all seeing the same fixed configuration (and clock, when given).</summary>
    private sealed class Kit
    {
        public Kit(IServiceScope scope, BookingConfiguration configuration, TimeProvider? clock = null)
        {
            var sp = scope.ServiceProvider;
            var provider = new FixedConfigurationProvider(configuration);
            clock ??= TimeProvider.System;
            List<IBookingCommandGuard> guards =
            [
                ActivatorUtilities.CreateInstance<PackageReturnGuard>(sp),
                ActivatorUtilities.CreateInstance<WaitingListOfferGuard>(sp, provider),
            ];
            Engine = ActivatorUtilities.CreateInstance<AppointmentBookingService>(sp, provider, guards, clock);
            Recurrence = ActivatorUtilities.CreateInstance<RecurrenceService>(sp, provider, Engine, clock);
            WaitingLists = ActivatorUtilities.CreateInstance<WaitingListService>(sp, provider, Engine);
            Packages = ActivatorUtilities.CreateInstance<PackageService>(sp, provider, clock);
            Extras = ActivatorUtilities.CreateInstance<AppointmentExtrasService>(sp, provider, Engine);
            Maintenance = ActivatorUtilities.CreateInstance<BookingMaintenanceService>(sp, Recurrence, WaitingLists, clock);
            Appointments = sp.GetRequiredService<IAppointmentRepository>();
        }

        public AppointmentBookingService Engine { get; }

        public RecurrenceService Recurrence { get; }

        public WaitingListService WaitingLists { get; }

        public PackageService Packages { get; }

        public AppointmentExtrasService Extras { get; }

        public BookingMaintenanceService Maintenance { get; }

        public IAppointmentRepository Appointments { get; }
    }

    private static async Task<string> RefusedAsync(Func<Task> action)
    {
        var refused = await Assert.ThrowsAnyAsync<BookerException>(action);
        return refused is BookingConflictException conflict ? "Booking.Conflict." + conflict.OwnerKind : refused.ReasonCode;
    }

    // ------------------------------------------------------------------ Recurrence

    [Fact]
    public async Task A_weekly_series_stays_at_18_00_London_time_across_the_clock_change_and_reports_dates_it_cannot_book()
    {
        var world = await BookingWorld.CreateAsync(Services, "Series DST", Ct);
        var coach = await world.StaffAsync("Coach", Ct, 9, 20);
        var lesson = await world.ServiceAsync("Lesson", 60, Ct, staffIds: [coach]);
        var pupil = await world.CustomerAsync("Pupil", Ct);
        var other = await world.CustomerAsync("Other", Ct);
        var monday = new DateOnly(2030, 10, 14);
        DateTime At18(DateOnly date) => BookingClock.ToUtc(date.ToDateTime(new TimeOnly(18, 0)), "Europe/London");

        using var scope = Services.CreateScope();
        var kit = new Kit(scope, Repeating, ClockAt(new DateTime(2030, 10, 1, 0, 0, 0, DateTimeKind.Utc)));

        // The coach is already booked on the second Monday, so that date cannot be part of the series.
        await kit.Engine.CreateAsync(world.Request(At18(monday.AddDays(7)), lesson, other), Ct);

        var result = await kit.Recurrence.CreateSeriesAsync(world.Request(At18(monday), lesson, pupil),
            new RecurrenceRequest(RecurrenceFrequency.Weekly, Count: 4), Ct);

        Assert.Equal([monday, monday.AddDays(14), monday.AddDays(21)], result.Created.Select(o => o.OccurrenceDate));
        var conflict = Assert.Single(result.Conflicts);
        Assert.Equal(monday.AddDays(7), conflict.Date);
        Assert.Equal("Booking.StaffUnavailable", conflict.ReasonCode);

        // 18:00 BST is 17:00 UTC; after the clocks go back on 27 October, 18:00 GMT is 18:00 UTC.
        Assert.Equal([17, 18, 18], result.Created.Select(o => o.StartUtc.Hour));
        Assert.All(result.Created, o => Assert.Equal(new TimeOnly(18, 0), TimeOnly.FromDateTime(BookingClock.ToLocal(o.StartUtc, "Europe/London"))));

        // The conflicting date can be booked at another time, and then it is part of the series.
        var moved = await kit.Recurrence.BookDateAtAsync(world.Owner.TenantId, world.Owner.UserId, result.RecurrenceRuleId, monday.AddDays(7),
            BookingClock.ToUtc(monday.AddDays(7).ToDateTime(new TimeOnly(19, 0)), "Europe/London"), Ct);
        var series = (await kit.Recurrence.GetSeriesAsync(world.Owner.TenantId, result.RecurrenceRuleId, Ct))!;
        Assert.Equal(4, series.Occurrences.Count);
        var stored = (await kit.Appointments.GetAsync(world.Owner.TenantId, moved.AppointmentId, Ct))!;
        Assert.Equal(result.RecurrenceRuleId, stored.Appointment.RecurrenceRuleId);
        Assert.Equal(monday.AddDays(7), stored.Appointment.OccurrenceLocalDate);

        // A date already in the series cannot be booked twice or skipped.
        Assert.Equal("Recurrence.DateInvalid", await RefusedAsync(() => kit.Recurrence.SkipDateAsync(world.Owner.TenantId, world.Owner.UserId, result.RecurrenceRuleId, monday, Ct)));
    }

    [Fact]
    public async Task A_series_in_Paris_keeps_its_local_time_across_the_clock_change()
    {
        var world = await BookingWorld.CreateAsync(Services, "Series Paris", Ct);
        int paris;
        using (var setup = Services.CreateScope())
        {
            var locations = setup.ServiceProvider.GetRequiredService<ILocationRepository>();
            paris = await locations.CreateAsync(world.Actor, new LocationInput("Paris", "Europe/Paris", null, 0, null), Ct);
            await locations.ReplaceOpeningHoursAsync(world.Actor, paris, BookingWorld.EveryDay(8, 21), Ct);
        }

        var coach = await world.StaffAsync("Entraîneur", Ct, 8, 21);
        var lesson = await world.ServiceAsync("Cours", 60, Ct, staffIds: [coach]);
        var pupil = await world.CustomerAsync("Élève", Ct);
        var monday = new DateOnly(2030, 10, 21);

        using var scope = Services.CreateScope();
        var kit = new Kit(scope, Repeating with { TimeZoneId = "Europe/Paris", CurrencyCode = "EUR" }, ClockAt(new DateTime(2030, 10, 1, 0, 0, 0, DateTimeKind.Utc)));
        var start = BookingClock.ToUtc(monday.ToDateTime(new TimeOnly(18, 0)), "Europe/Paris");
        var result = await kit.Recurrence.CreateSeriesAsync(world.Request(start, lesson, pupil, r => r with { LocationId = paris }),
            new RecurrenceRequest(RecurrenceFrequency.Weekly, Count: 2), Ct);

        // 18:00 CEST is 16:00 UTC; a week later, 18:00 CET is 17:00 UTC.
        Assert.Equal([16, 17], result.Created.Select(o => o.StartUtc.Hour));
        Assert.Empty(result.Conflicts);
    }

    [Fact]
    public async Task Recurrence_is_refused_when_off_and_the_horizon_job_extends_series_when_on()
    {
        var world = await BookingWorld.CreateAsync(Services, "Series Horizon", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var lesson = await world.ServiceAsync("Lesson", 60, Ct, staffIds: [coach]);
        var pupil = await world.CustomerAsync("Pupil", Ct);
        var start = BookingWorld.At(10);
        var now = new DateTime(2030, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        using (var offScope = Services.CreateScope())
        {
            var off = new Kit(offScope, Plain, ClockAt(now));
            Assert.Equal("Recurrence.Disabled", await RefusedAsync(() => off.Recurrence.CreateSeriesAsync(world.Request(start, lesson, pupil),
                new RecurrenceRequest(RecurrenceFrequency.Weekly, Count: 3), Ct)));
            Assert.Equal("Recurrence.FrequencyNotAllowed", await RefusedAsync(() => new Kit(offScope, Repeating with { RecurrenceFrequencies = ["Weekly"] }, ClockAt(now))
                .Recurrence.CreateSeriesAsync(world.Request(start, lesson, pupil), new RecurrenceRequest(RecurrenceFrequency.Daily, Count: 3), Ct)));
        }

        // A two-week horizon: ten weekly lessons, of which only those in the next two weeks are created now.
        long ruleId;
        using (var scope = Services.CreateScope())
        {
            var kit = new Kit(scope, Repeating with { RecurrenceHorizonWeeks = 2 }, ClockAt(now));
            var result = await kit.Recurrence.CreateSeriesAsync(world.Request(start, lesson, pupil), new RecurrenceRequest(RecurrenceFrequency.Weekly, Count: 10), Ct);
            ruleId = result.RecurrenceRuleId;
            Assert.Equal(2, result.Created.Count); // 3 and 10 June; 17 June is beyond 1 June + 2 weeks
        }

        // Four weeks later the job creates the lessons that have come within the horizon, once.
        using (var scope = Services.CreateScope())
        {
            var kit = new Kit(scope, Repeating with { RecurrenceHorizonWeeks = 2 }, ClockAt(now.AddDays(28)));
            var outcome = await kit.Maintenance.RunAsync(Ct);
            Assert.True(outcome.SeriesExtended >= 1);
            var series = (await kit.Recurrence.GetSeriesAsync(world.Owner.TenantId, ruleId, Ct))!;
            Assert.Equal(6, series.Occurrences.Count); // up to 8 July: 29 June plus two weeks is 13 July
            Assert.Empty((await kit.Recurrence.MaterialiseAsync(world.Owner.TenantId, null, ruleId, Ct)).Created);
        }

        // With recurrence switched off, the job leaves the series as it is.
        using (var scope = Services.CreateScope())
        {
            var kit = new Kit(scope, Plain, ClockAt(now.AddDays(70)));
            Assert.Empty((await kit.Recurrence.MaterialiseAsync(world.Owner.TenantId, null, ruleId, Ct)).Created);
            Assert.Equal(6, (await kit.Recurrence.GetSeriesAsync(world.Owner.TenantId, ruleId, Ct))!.Occurrences.Count);
        }
    }

    [Fact]
    public async Task Changing_or_cancelling_this_and_following_splits_or_ends_the_series()
    {
        var world = await BookingWorld.CreateAsync(Services, "Series Split", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var lesson = await world.ServiceAsync("Lesson", 60, Ct, staffIds: [coach]);
        var pupil = await world.CustomerAsync("Pupil", Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;

        using var scope = Services.CreateScope();
        var kit = new Kit(scope, Repeating, ClockAt(new DateTime(2030, 6, 1, 0, 0, 0, DateTimeKind.Utc)));
        var first = await kit.Recurrence.CreateSeriesAsync(world.Request(BookingWorld.At(10), lesson, pupil), new RecurrenceRequest(RecurrenceFrequency.Weekly, Count: 6), Ct);
        Assert.Equal(6, first.Created.Count);

        // The third lesson and those after it move from Monday 10:00 to Tuesday 11:00.
        var third = first.Created[2];
        var thirdDetails = (await kit.Appointments.GetAsync(tenant, third.AppointmentId, Ct))!;
        var tuesday = BookingWorld.At(11, dayOffset: 15);
        var split = await kit.Recurrence.ChangeThisAndFollowingAsync(tenant, user, third.AppointmentId, thirdDetails.Appointment.RowVersion, tuesday, cancellationToken: Ct);

        var old = (await kit.Recurrence.GetSeriesAsync(tenant, first.RecurrenceRuleId, Ct))!;
        Assert.Equal(BookingWorld.Day.AddDays(13), old.Rule.Pattern.EndDate);
        Assert.Equal(2, old.Occurrences.Count(o => o.StatusCode != "Cancelled"));
        Assert.All(old.Occurrences.Where(o => o.OccurrenceDate > BookingWorld.Day.AddDays(14)), o => Assert.Equal("Cancelled", o.StatusCode));

        var renewed = (await kit.Recurrence.GetSeriesAsync(tenant, split.RecurrenceRuleId, Ct))!;
        Assert.Equal(first.RecurrenceRuleId, renewed.Rule.ParentRecurrenceRuleId);
        Assert.Equal(4, renewed.Occurrences.Count);
        Assert.All(renewed.Occurrences, o => Assert.Equal(DayOfWeek.Tuesday, o.OccurrenceDate.DayOfWeek));
        Assert.All(renewed.Occurrences, o => Assert.Equal(new TimeOnly(11, 0), TimeOnly.FromDateTime(BookingClock.ToLocal(o.StartUtc, "Europe/London"))));
        Assert.Contains(renewed.Occurrences, o => o.AppointmentId == third.AppointmentId);

        // Cancelling from the second Tuesday onwards cancels it and the rest, and ends the new series.
        var secondTuesday = renewed.Occurrences.OrderBy(o => o.OccurrenceDate).ElementAt(1);
        await kit.Recurrence.CancelThisAndFollowingAsync(tenant, user, secondTuesday.AppointmentId, cancellationToken: Ct);
        var ended = (await kit.Recurrence.GetSeriesAsync(tenant, split.RecurrenceRuleId, Ct))!;
        Assert.Equal(1, ended.Occurrences.Count(o => o.StatusCode != "Cancelled"));
        Assert.Equal(secondTuesday.OccurrenceDate.AddDays(-1), ended.Rule.Pattern.EndDate);

        // An appointment that is not in a series has no "following".
        var single = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(16), lesson, pupil), Ct);
        Assert.Equal("Recurrence.NotInSeries", await RefusedAsync(() => kit.Recurrence.CancelThisAndFollowingAsync(tenant, user, single.AppointmentId, cancellationToken: Ct)));
    }

    // ------------------------------------------------------------------ Waiting lists

    [Fact]
    public async Task A_cancelled_place_is_offered_to_the_waiting_list_in_order_and_accepting_books_it()
    {
        var world = await BookingWorld.CreateAsync(Services, "Waiting Classes", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var yoga = await world.ServiceAsync("Yoga", 60, Ct, capacity: 2, staffIds: [coach]);
        var amy = await world.CustomerAsync("Amy", Ct);
        var bea = await world.CustomerAsync("Bea", Ct);
        var cat = await world.CustomerAsync("Cat", Ct);
        var dot = await world.CustomerAsync("Dot", Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;

        using var scope = Services.CreateScope();
        var kit = new Kit(scope, Classes);
        var session = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(9), yoga, amy), Ct);

        // Places are free: joining the waiting list is refused; book directly instead.
        Assert.Equal("WaitingList.PlacesAvailable", await RefusedAsync(() => kit.WaitingLists.JoinAsync(tenant, user, new WaitingListRequest(cat, session.AppointmentId), cancellationToken: Ct)));
        await kit.Engine.AddAttendeeAsync(tenant, user, session.AppointmentId, new BookingAttendee(bea), cancellationToken: Ct);

        var catEntry = await kit.WaitingLists.JoinAsync(tenant, user, new WaitingListRequest(cat, session.AppointmentId), cancellationToken: Ct);
        var dotEntry = await kit.WaitingLists.JoinAsync(tenant, user, new WaitingListRequest(dot, session.AppointmentId), cancellationToken: Ct);

        // Bea drops out: the place is offered to Cat, who joined first, in the same transaction.
        var details = (await kit.Appointments.GetAsync(tenant, session.AppointmentId, Ct))!;
        await kit.Engine.RemoveAttendeeAsync(tenant, user, details.ActiveAttendees.Single(a => a.CustomerId == bea).AppointmentAttendeeId, cancellationToken: Ct);
        var open = await kit.WaitingLists.ListOpenAsync(tenant, session.AppointmentId, Ct);
        Assert.Equal(WaitingListStatus.Offered, open.Single(e => e.WaitingListEntryId == catEntry).Status);
        Assert.Equal(WaitingListStatus.Waiting, open.Single(e => e.WaitingListEntryId == dotEntry).Status);

        // Dot cannot take Cat's offer; Cat accepts and is booked into the session.
        Assert.Equal("WaitingList.StatusInvalid", await RefusedAsync(() => kit.WaitingLists.AcceptAsync(tenant, user, dotEntry, cancellationToken: Ct)));
        Assert.Equal(session.AppointmentId, await kit.WaitingLists.AcceptAsync(tenant, user, catEntry, cancellationToken: Ct));
        var after = (await kit.Appointments.GetAsync(tenant, session.AppointmentId, Ct))!;
        Assert.Equal([amy, cat], after.ActiveAttendees.Select(a => a.CustomerId).Order());
        Assert.Equal(WaitingListStatus.Accepted, (await scope.ServiceProvider.GetRequiredService<IWaitingListRepository>().GetAsync(tenant, catEntry, Ct))!.Status);

        // Cancelling the whole session closes its waiting list.
        await kit.Engine.CancelAsync(tenant, user, session.AppointmentId, after.Appointment.RowVersion, cancellationToken: Ct);
        Assert.Empty(await kit.WaitingLists.ListOpenAsync(tenant, session.AppointmentId, Ct));
    }

    [Fact]
    public async Task A_cancelled_appointment_is_offered_to_someone_waiting_for_that_service_and_time()
    {
        var world = await BookingWorld.CreateAsync(Services, "Waiting Salon", Ct);
        var anna = await world.StaffAsync("Anna", Ct);
        var cut = await world.ServiceAsync("Cut", 45, Ct, staffIds: [anna]);
        var eve = await world.CustomerAsync("Eve", Ct);
        var fay = await world.CustomerAsync("Fay", Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;
        var configuration = Plain with { WaitingList = true, WaitingListAutoOffer = true, WaitingListOfferMinutes = 60 };

        using var scope = Services.CreateScope();
        var kit = new Kit(scope, configuration);
        var taken = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(14), cut, eve), Ct);
        var entry = await kit.WaitingLists.JoinAsync(tenant, user,
            new WaitingListRequest(fay, ServiceId: cut, PreferredFromUtc: BookingWorld.At(12), PreferredToUtc: BookingWorld.At(17)), cancellationToken: Ct);

        await kit.Engine.CancelAsync(tenant, user, taken.AppointmentId, taken.RowVersion, cancellationToken: Ct);
        var offered = (await kit.WaitingLists.ListOpenAsync(tenant, null, Ct)).Single(e => e.WaitingListEntryId == entry);
        Assert.Equal(WaitingListStatus.Offered, offered.Status);
        Assert.Equal(BookingWorld.At(14), offered.OfferedStartUtc);

        var booked = await kit.WaitingLists.AcceptAsync(tenant, user, entry, cancellationToken: Ct);
        var details = (await kit.Appointments.GetAsync(tenant, booked, Ct))!;
        Assert.Equal(BookingWorld.At(14), details.Appointment.StartUtc);
        Assert.Equal(fay, details.ActiveAttendees.Single().CustomerId);
        Assert.Equal(anna, details.Staff.Single().OwnerId);
    }

    [Fact]
    public async Task Expired_offers_pass_to_the_next_customer_and_waiting_lists_can_be_switched_off()
    {
        var world = await BookingWorld.CreateAsync(Services, "Waiting Expiry", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var spin = await world.ServiceAsync("Spin", 45, Ct, capacity: 1, staffIds: [coach]);
        var gil = await world.CustomerAsync("Gil", Ct);
        var hal = await world.CustomerAsync("Hal", Ct);
        var ivy = await world.CustomerAsync("Ivy", Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;

        using (var offScope = Services.CreateScope())
        {
            var off = new Kit(offScope, Classes with { WaitingList = false });
            var full = await off.Engine.CreateAsync(world.Request(BookingWorld.At(9), spin, gil, r => r with { Capacity = 1 }), Ct);
            Assert.Equal("WaitingList.Disabled", await RefusedAsync(() => off.WaitingLists.JoinAsync(tenant, user, new WaitingListRequest(hal, full.AppointmentId), cancellationToken: Ct)));
        }

        // Offers that expire at once (0 minutes), and staff make offers by hand.
        using var scope = Services.CreateScope();
        var kit = new Kit(scope, Classes with { WaitingListOfferMinutes = 0, WaitingListAutoOffer = false });
        var session = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(10), spin, gil, r => r with { Capacity = 1 }), Ct);
        var halEntry = await kit.WaitingLists.JoinAsync(tenant, user, new WaitingListRequest(hal, session.AppointmentId), cancellationToken: Ct);
        var ivyEntry = await kit.WaitingLists.JoinAsync(tenant, user, new WaitingListRequest(ivy, session.AppointmentId), cancellationToken: Ct);

        // No automatic offer when Gil leaves; nothing is offered until staff ask.
        var gilPlace = (await kit.Appointments.GetAsync(tenant, session.AppointmentId, Ct))!.ActiveAttendees.Single().AppointmentAttendeeId;
        await kit.Engine.RemoveAttendeeAsync(tenant, user, gilPlace, cancellationToken: Ct);
        Assert.All(await kit.WaitingLists.ListOpenAsync(tenant, session.AppointmentId, Ct), e => Assert.Equal(WaitingListStatus.Waiting, e.Status));
        Assert.Equal([halEntry], await kit.WaitingLists.OfferAsync(tenant, session.AppointmentId, cancellationToken: Ct));

        // Hal's offer has already run out: accepting is refused, and the job passes the place on to Ivy.
        await Task.Delay(1100, Ct);
        Assert.Equal("WaitingList.OfferExpired", await RefusedAsync(() => kit.WaitingLists.AcceptAsync(tenant, user, halEntry, cancellationToken: Ct)));
        var auto = new Kit(scope, Classes with { WaitingListOfferMinutes = 60 });
        Assert.True(await auto.WaitingLists.ExpireOffersAsync(Ct) >= 1);
        var repository = scope.ServiceProvider.GetRequiredService<IWaitingListRepository>();
        Assert.Equal(WaitingListStatus.Expired, (await repository.GetAsync(tenant, halEntry, Ct))!.Status);
        Assert.Equal(WaitingListStatus.Offered, (await repository.GetAsync(tenant, ivyEntry, Ct))!.Status);
        await auto.WaitingLists.AcceptAsync(tenant, user, ivyEntry, cancellationToken: Ct);
        Assert.Equal(ivy, (await kit.Appointments.GetAsync(tenant, session.AppointmentId, Ct))!.ActiveAttendees.Single().CustomerId);
    }

    // ------------------------------------------------------------------ Capacity and attendance

    [Fact]
    public async Task Twelve_people_racing_for_eight_places_fill_the_session_exactly_and_attendance_follows_configuration()
    {
        var world = await BookingWorld.CreateAsync(Services, "Capacity Race", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var circuit = await world.ServiceAsync("Circuit", 60, Ct, capacity: 8, staffIds: [coach]);
        var customers = new List<long>();
        for (var i = 0; i < 12; i++)
        {
            customers.Add(await world.CustomerAsync("Runner " + i, Ct));
        }

        var tenant = world.Owner.TenantId;
        var configuration = Classes with { DefaultGroupCapacity = 8 };
        long sessionId;
        using (var scope = Services.CreateScope())
        {
            sessionId = (await new Kit(scope, configuration).Engine.CreateAsync(world.Request(BookingWorld.At(14), circuit, 0, r => r with { Attendees = [] }), Ct)).AppointmentId;
        }

        using var gate = new SemaphoreSlim(0);
        var attempts = customers.Select(async customer =>
        {
            using var inner = Services.CreateScope();
            var kit = new Kit(inner, configuration);
            await gate.WaitAsync(Ct);
            try
            {
                await kit.Engine.AddAttendeeAsync(tenant, world.Owner.UserId, sessionId, new BookingAttendee(customer), cancellationToken: Ct);
                return true;
            }
            catch (CapacityExceededException)
            {
                return false;
            }
        }).ToList();
        gate.Release(customers.Count);
        var results = await Task.WhenAll(attempts);
        Assert.Equal(8, results.Count(r => r));

        using var check = Services.CreateScope();
        var on = new Kit(check, configuration);
        var details = (await on.Appointments.GetAsync(tenant, sessionId, Ct))!;
        Assert.Equal(8, details.ActiveAttendees.Sum(a => a.Places));

        // Attendance uses the business's values; another value, or attendance when it is off, is refused.
        var someone = details.ActiveAttendees.First().AppointmentAttendeeId;
        await on.Extras.SetAttendanceAsync(tenant, world.Owner.UserId, someone, "Attended", Ct);
        Assert.Equal("Attended", (await on.Appointments.GetAsync(tenant, sessionId, Ct))!.Attendees.Single(a => a.AppointmentAttendeeId == someone).AttendanceStatus);
        Assert.Equal("Attendance.StatusInvalid", await RefusedAsync(() => on.Extras.SetAttendanceAsync(tenant, world.Owner.UserId, someone, "Late", Ct)));
        Assert.Equal("Attendance.Disabled", await RefusedAsync(() => new Kit(check, configuration with { AttendanceStatuses = [] }).Extras
            .SetAttendanceAsync(tenant, world.Owner.UserId, someone, "Attended", Ct)));

        // Without group sessions the same service books one person only.
        var single = await new Kit(check, Plain).Engine.CreateAsync(world.Request(BookingWorld.At(16), circuit, customers[0]), Ct);
        Assert.Equal(1, single.Plan.Capacity);
    }

    // ------------------------------------------------------------------ Session packages

    [Fact]
    public async Task Ten_simultaneous_redemptions_of_a_five_session_package_use_exactly_five_and_cancelling_gives_one_back()
    {
        var world = await BookingWorld.CreateAsync(Services, "Package Race", Ct);
        var coach = await world.StaffAsync("Coach", Ct, 7, 22);
        var pt = await world.ServiceAsync("Personal training", 30, Ct, staffIds: [coach]);
        var jo = await world.CustomerAsync("Jo", Ct);
        var kim = await world.CustomerAsync("Kim", Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;

        int packageId;
        long owned;
        var attendees = new List<(long AppointmentId, long AttendeeId)>();
        using (var scope = Services.CreateScope())
        {
            var kit = new Kit(scope, Classes);
            packageId = await kit.Packages.SavePackageAsync(world.Actor, null, null, new ServicePackageInput("Five sessions", pt, 5, 100m, 90, true), Ct);
            owned = await kit.Packages.SellAsync(tenant, user, jo, packageId, Ct);
            for (var i = 0; i < 10; i++)
            {
                var booked = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(8 + i), pt, jo), Ct);
                var details = (await kit.Appointments.GetAsync(tenant, booked.AppointmentId, Ct))!;
                attendees.Add((booked.AppointmentId, details.ActiveAttendees.Single().AppointmentAttendeeId));
            }

            // Someone else's package, or a package while packages are off, cannot be used.
            var kimBooking = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(9, dayOffset: 1), pt, kim), Ct);
            var kimPlace = (await kit.Appointments.GetAsync(tenant, kimBooking.AppointmentId, Ct))!.ActiveAttendees.Single().AppointmentAttendeeId;
            Assert.Equal("Packages.NotForCustomer", await RefusedAsync(() => kit.Packages.RedeemAsync(tenant, user, kimPlace, owned, cancellationToken: Ct)));
            Assert.Equal("Packages.Disabled", await RefusedAsync(() => new Kit(scope, Plain).Packages.RedeemAsync(tenant, user, attendees[0].AttendeeId, owned, cancellationToken: Ct)));
        }

        using var gate = new SemaphoreSlim(0);
        var attempts = attendees.Select(async place =>
        {
            using var inner = Services.CreateScope();
            var kit = new Kit(inner, Classes);
            await gate.WaitAsync(Ct);
            try
            {
                await kit.Packages.RedeemAsync(tenant, user, place.AttendeeId, owned, cancellationToken: Ct);
                return (place.AppointmentId, Used: true);
            }
            catch (DomainValidationException refused) when (refused.ReasonCode == "Packages.NoSessionsLeft")
            {
                return (place.AppointmentId, Used: false);
            }
        }).ToList();
        gate.Release(attendees.Count);
        var results = await Task.WhenAll(attempts);
        Assert.Equal(5, results.Count(r => r.Used));

        using var check = Services.CreateScope();
        var on = new Kit(check, Classes);
        var package = (await on.Packages.ListForCustomerAsync(tenant, jo, Ct)).Single();
        Assert.Equal(5, package.SessionsUsed);
        Assert.Equal(0, package.SessionsLeft);
        Assert.Empty(await on.Packages.UsableAsync(tenant, jo, pt, Ct));

        // A place paid with the package cannot be paid twice; cancelling the appointment gives its session back.
        var paid = results.First(r => r.Used).AppointmentId;
        var paidPlace = attendees.Single(a => a.AppointmentId == paid).AttendeeId;
        Assert.Equal("Packages.AlreadyUsed", await RefusedAsync(() => on.Packages.RedeemAsync(tenant, user, paidPlace, owned, cancellationToken: Ct)));
        var paidDetails = (await on.Appointments.GetAsync(tenant, paid, Ct))!;
        Assert.Equal(owned, paidDetails.ActiveAttendees.Single().CustomerPackageId);
        await on.Engine.CancelAsync(tenant, user, paid, paidDetails.Appointment.RowVersion, cancellationToken: Ct);
        Assert.Equal(4, (await on.Packages.ListForCustomerAsync(tenant, jo, Ct)).Single().SessionsUsed);
    }

    // ------------------------------------------------------------------ Linked appointments

    [Fact]
    public async Task A_follow_up_is_booked_and_linked_in_one_step_only_with_a_configured_kind()
    {
        var world = await BookingWorld.CreateAsync(Services, "Linked Clinic", Ct);
        var doctor = await world.StaffAsync("Doctor", Ct);
        var visit = await world.ServiceAsync("Visit", 30, Ct, staffIds: [doctor]);
        var lea = await world.CustomerAsync("Lea", Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;

        using var scope = Services.CreateScope();
        var kit = new Kit(scope, Plain with { LinkKinds = ["FollowUp"] });
        var first = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(9), visit, lea), Ct);
        var followUp = await kit.Extras.BookLinkedAsync(first.AppointmentId, "FollowUp", world.Request(BookingWorld.At(9, dayOffset: 14), visit, lea), Ct);

        var link = Assert.Single(await kit.Extras.ListLinksAsync(tenant, first.AppointmentId, Ct));
        Assert.Equal(first.AppointmentId, link.FromAppointmentId);
        Assert.Equal(followUp.AppointmentId, link.ToAppointmentId);
        Assert.Equal(BookingWorld.At(9, dayOffset: 14), link.ToStartUtc);
        Assert.Single(await kit.Extras.ListLinksAsync(tenant, followUp.AppointmentId, Ct));

        // A kind the business doesn't use is refused before anything is booked; so is linking when links are off.
        Assert.Equal("Links.KindInvalid", await RefusedAsync(() => kit.Extras.BookLinkedAsync(first.AppointmentId, "Collection", world.Request(BookingWorld.At(11), visit, lea), Ct)));
        Assert.Equal("Links.Disabled", await RefusedAsync(() => new Kit(scope, Plain).Extras.LinkAsync(tenant, user, first.AppointmentId, followUp.AppointmentId, "FollowUp", Ct)));
    }

    // ------------------------------------------------------------------ Service areas

    [Fact]
    public async Task Mobile_staff_are_chosen_by_the_area_of_the_customers_address_with_its_travel_time()
    {
        var world = await BookingWorld.CreateAsync(Services, "Mobile Grooming", Ct);
        var north = await world.StaffAsync("North van", Ct);
        var south = await world.StaffAsync("South van", Ct);
        var groom = await world.ServiceAsync("Groom", 60, Ct, staffIds: [north, south]);

        long inArea, outside;
        using (var setup = Services.CreateScope())
        {
            var customers = setup.ServiceProvider.GetRequiredService<ICustomerRepository>();
            inArea = await customers.CreateAsync(world.Actor, new CustomerInput("Mia", null, null, null, null, null, true, true,
                new PostalAddress("1 High Street", null, "London", null, "SW1A 1AA", "GB")), Ct);
            outside = await customers.CreateAsync(world.Actor, new CustomerInput("Ned", null, null, null, null, null, true, true,
                new PostalAddress("2 Low Road", null, "Manchester", null, "M1 1AE", "GB")), Ct);
            var areas = setup.ServiceProvider.GetRequiredService<IServiceAreaRepository>();
            await areas.SaveAsync(world.Actor, null, null, new ServiceAreaInput("South West", 20, true, ["SW1", "SW2"], [south]), Ct);
            await areas.SaveAsync(world.Actor, null, null, new ServiceAreaInput("All of SW", 5, true, ["SW"], [north, south]), Ct);
        }

        var mobile = Plain with { CustomerPremises = true, ServiceAreas = true, TravelPerServiceArea = true, TravelMinutes = 10 };
        using var scope = Services.CreateScope();
        var kit = new Kit(scope, mobile);

        // SW1A matches "SW1" (the longest prefix), so only the south van goes, with 20 minutes' travel each way.
        var booked = await kit.Engine.CreateAsync(world.Request(BookingWorld.At(10), groom, inArea), Ct);
        var van = Assert.Single(booked.Plan.Staff);
        Assert.Equal(south, van.OwnerId);
        Assert.Equal(BookingWorld.At(9, 40), van.Block.Start);
        Assert.Equal(BookingWorld.At(11, 20), van.Block.End);

        Assert.Equal("Booking.StaffOutsideArea", await RefusedAsync(() => kit.Engine.CreateAsync(world.Request(BookingWorld.At(13), groom, inArea, r => r with { StaffIds = [north] }), Ct)));
        Assert.Equal("Booking.OutsideServiceArea", await RefusedAsync(() => kit.Engine.CreateAsync(world.Request(BookingWorld.At(13), groom, outside), Ct)));

        // With service areas off the same address books either van, with the default travel time.
        var anywhere = await new Kit(scope, mobile with { ServiceAreas = false }).Engine.CreateAsync(world.Request(BookingWorld.At(15), groom, outside), Ct);
        Assert.Equal(BookingWorld.At(14, 50), Assert.Single(anywhere.Plan.Staff).Block.Start);
    }

    // ------------------------------------------------------------------ Resource combinations

    [Fact]
    public async Task A_band_too_big_for_any_room_gets_two_rooms_together_only_with_combinations_on()
    {
        var world = await BookingWorld.CreateAsync(Services, "Combined Rooms", Ct);
        await StudioTemplate.ApplyAsync(sql.OpenAdminAsync, Services, world.Owner.TenantId, world.Owner.UserId, Ct);
        var roomType = await world.ResourceTypeAsync("Room", pooled: false, Ct);
        var east = await world.ResourceAsync(roomType, "East", 4, Ct);
        var west = await world.ResourceAsync(roomType, "West", 4, Ct);
        var hall = await world.ResourceAsync(roomType, "Hall", 6, Ct);
        var hire = await world.ServiceAsync("Hire", 120, Ct, requirements: [new ServiceRequirement(RequirementKind.Resource, roomType, 1)]);
        var band = await world.CustomerAsync("Band", Ct);
        var tenant = world.Owner.TenantId;
        int musicians;
        using (var setup = Services.CreateScope())
        {
            musicians = (await setup.ServiceProvider.GetRequiredService<Application.Configuration.ICustomFieldRepository>().ListAsync(tenant, FieldEntity.Appointment, Ct))
                .Single(f => f.CountsAsAttendees).CustomFieldDefinitionId;
            var combinations = setup.ServiceProvider.GetRequiredService<IResourceCombinationRepository>();
            Assert.Equal("Combinations.MembersInvalid", await RefusedAsync(() =>
                combinations.SaveAsync(world.Actor, null, null, new ResourceCombinationInput("Just one", true, 0, [east]), Ct)));
            await combinations.SaveAsync(world.Actor, null, null, new ResourceCombinationInput("East and West", true, 0, [east, west]), Ct);
            Assert.Equal([east, west], Assert.Single(await combinations.ListAsync(tenant, Ct)).ResourceIds.Order());
        }

        BookingRequest Band(int players, int hour) => world.Request(BookingWorld.At(hour), hire, band, r => r with
        {
            FieldValues = [new Application.Configuration.CustomFieldValue(musicians, Number: players)],
        });

        var rooms = Plain with { StaffMode = AllocationMode.None, ResourceMode = AllocationMode.Required };
        using var scope = Services.CreateScope();
        var on = new Kit(scope, rooms with { AllowResourceCombinations = true });
        var off = new Kit(scope, rooms);

        // Six players fit the hall; seven fit no single room, so East and West are booked together.
        Assert.Equal([hall], (await on.Engine.CreateAsync(Band(6, 9), Ct)).Plan.Resources.Select(r => r.OwnerId));
        var combined = await on.Engine.CreateAsync(Band(7, 12), Ct);
        Assert.Equal([east, west], combined.Plan.Resources.Select(r => r.OwnerId).Order());
        var stored = (await on.Appointments.GetAsync(tenant, combined.AppointmentId, Ct))!;
        Assert.Equal(2, stored.Resources.Count);

        // East and West are taken at noon, so a four-piece gets the hall; after that a duo finds nothing free.
        Assert.Equal([hall], (await on.Engine.CreateAsync(Band(4, 12), Ct)).Plan.Resources.Select(r => r.OwnerId));
        Assert.Equal("Booking.NoResourceAvailable", await RefusedAsync(() => on.Engine.CreateAsync(Band(2, 12), Ct)));

        // Off, or more players than the combination holds: refused.
        Assert.Equal("Booking.NoResourceAvailable", await RefusedAsync(() => off.Engine.CreateAsync(Band(7, 18), Ct)));
        Assert.Equal("Booking.NoResourceAvailable", await RefusedAsync(() => on.Engine.CreateAsync(Band(9, 18), Ct)));
    }
}
