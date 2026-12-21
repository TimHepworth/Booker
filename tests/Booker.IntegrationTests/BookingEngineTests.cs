using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 4: the generic booking engine through the real procedures. The same engine books a salon (staff), a
/// workshop (technician and bay) and a studio (room with per-room hourly rates), and conflicting bookings made at
/// the same moment cannot both succeed.
/// </summary>
public sealed class BookingEngineTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    private static readonly BookingConfiguration Workshop = new()
    {
        TimeZoneId = "Europe/London",
        CurrencyCode = "GBP",
        StaffMode = AllocationMode.Required,
        ResourceMode = AllocationMode.Required,
        UsesBuffers = true,
        VariableDuration = true,
        MinDurationMinutes = 30,
        MaxDurationMinutes = 480,
        DurationStepMinutes = 30,
    };

    private static readonly BookingConfiguration Studio = new()
    {
        TimeZoneId = "Europe/London",
        CurrencyCode = "GBP",
        StaffMode = AllocationMode.None,
        ResourceMode = AllocationMode.Required,
        UsesBuffers = true,
        VariableDuration = true,
        MinDurationMinutes = 60,
        MaxDurationMinutes = 360,
        DurationStepMinutes = 30,
        CustomerSelectsDuration = true,
        DepositMode = "Percent",
        DepositValue = 25,
    };

    // ------------------------------------------------------------------ Three kinds of business, one engine

    [Fact]
    public async Task Salon_books_any_qualified_stylist_with_its_template_configuration()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Salon", Ct);
        using (var setup = Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(world.Owner.TenantId, world.Owner.UserId, 101, Ct);
        }

        var anna = await world.StaffAsync("Anna", Ct);
        var ben = await world.StaffAsync("Ben", Ct);
        var cut = await world.ServiceAsync("Cut", 45, Ct, price: 35m, cleanup: 5, staffIds: [anna, ben]);
        var alice = await world.CustomerAsync("Alice", Ct);
        var bob = await world.CustomerAsync("Bob", Ct);
        var cara = await world.CustomerAsync("Cara", Ct);

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope);
        var first = await engine.CreateAsync(world.Request(BookingWorld.At(10), cut, alice), Ct);
        var second = await engine.CreateAsync(world.Request(BookingWorld.At(10), cut, bob), Ct);

        Assert.Equal("Confirmed", first.Plan.StatusCode);
        Assert.Equal(35m, first.Plan.PriceAmount);
        Assert.Equal(8, first.BookingReference.Length);
        var staffUsed = new[] { first.Plan.Staff.Single().OwnerId, second.Plan.Staff.Single().OwnerId };
        Assert.Equal([anna, ben], staffUsed.Order());

        // The template's clean-up buffer holds the stylist five minutes after the appointment.
        Assert.Equal(BookingWorld.At(10, 50), first.Plan.Staff.Single().Block.End);

        var full = await Assert.ThrowsAsync<DomainValidationException>(() => engine.CreateAsync(world.Request(BookingWorld.At(10, 30), cut, cara), Ct));
        Assert.Equal("Booking.NoStaffAvailable", full.ReasonCode);

        // Straight after the clean-up there is room again.
        var later = await engine.CreateAsync(world.Request(BookingWorld.At(10, 50), cut, cara), Ct);
        Assert.Single(later.Plan.Staff);

        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, first.AppointmentId, Ct))!;
        Assert.Equal("Alice", Assert.Single(stored.Attendees).CustomerName);
        Assert.Equal("Cut", Assert.Single(stored.Services).Name);
        Assert.Equal("Confirmed", Assert.Single(stored.History).To);
    }

    [Fact]
    public async Task Workshop_books_a_technician_and_a_bay_together()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Workshop", Ct);
        var tom = await world.StaffAsync("Tom", Ct);
        var tess = await world.StaffAsync("Tess", Ct);
        var bayType = await world.ResourceTypeAsync("Bay", pooled: false, Ct);
        var bay = await world.ResourceAsync(bayType, "Bay 1", 1, Ct);
        var service = await world.ServiceAsync("Service", 120, Ct, price: 150m, staffIds: [tom, tess], requirements:
            [new ServiceRequirement(RequirementKind.Staff, null, 1), new ServiceRequirement(RequirementKind.Resource, bayType, 1)]);
        var dan = await world.CustomerAsync("Dan", Ct);
        var eve = await world.CustomerAsync("Eve", Ct);

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope, Workshop);
        var first = await engine.CreateAsync(world.Request(BookingWorld.At(9), service, dan, r => r with
        {
            Services = [new BookingServiceLine(service, 180)],
        }), Ct);
        Assert.Equal(bay, first.Plan.Resources.Single().OwnerId);
        Assert.Single(first.Plan.Staff);
        Assert.Equal(BookingWorld.At(12), first.Plan.EndUtc);

        // A second technician is free, but the only bay is not.
        var noBay = await Assert.ThrowsAsync<DomainValidationException>(() => engine.CreateAsync(world.Request(BookingWorld.At(10), service, eve), Ct));
        Assert.Equal("Booking.NoResourceAvailable", noBay.ReasonCode);

        var bay2 = await world.ResourceAsync(bayType, "Bay 2", 1, Ct);
        var second = await engine.CreateAsync(world.Request(BookingWorld.At(10), service, eve), Ct);
        Assert.Equal(bay2, second.Plan.Resources.Single().OwnerId);
        Assert.NotEqual(first.Plan.Staff.Single().OwnerId, second.Plan.Staff.Single().OwnerId);

        // Variable durations follow the configured step.
        var badLength = await Assert.ThrowsAsync<DomainValidationException>(() => engine.CreateAsync(world.Request(BookingWorld.At(14), service, eve, r => r with
        {
            Services = [new BookingServiceLine(service, 75)],
        }), Ct));
        Assert.Equal("Booking.DurationInvalid", badLength.ReasonCode);
    }

    [Fact]
    public async Task Studio_books_rooms_by_the_hour_with_a_price_per_room()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Studio", Ct);
        var roomType = await world.ResourceTypeAsync("Room", pooled: false, Ct);
        var small = await world.ResourceAsync(roomType, "Small room", 4, Ct);
        var large = await world.ResourceAsync(roomType, "Large room", 10, Ct);
        var hire = await world.ServiceAsync("Room hire", 120, Ct, price: 15m, mode: PricingMode.PerHour, cleanup: 15, requirements:
            new ServiceRequirement(RequirementKind.Resource, roomType, 1));
        using (var setup = Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<IServiceRepository>().ReplaceResourcesAsync(world.Actor, hire,
                [new ServiceResourceOption(small, 18m), new ServiceResourceOption(large, 30m)], Ct);
        }

        var band = await world.CustomerAsync("The Band", Ct);
        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope, Studio);

        // 150 minutes in the large room: three started hours at its own rate of 30.
        var large150 = await engine.CreateAsync(world.Request(BookingWorld.At(14), hire, band, r => r with
        {
            Services = [new BookingServiceLine(hire, 150)],
            ResourceIds = [large],
            Source = BookingSource.Staff,
        }), Ct);
        Assert.Equal(90m, large150.Plan.PriceAmount);
        Assert.Equal(22.5m, large150.Plan.DepositAmount);
        Assert.Empty(large150.Plan.Staff);

        // "Any room" at the same time gets the small room at its own rate.
        var any = await engine.CreateAsync(world.Request(BookingWorld.At(14), hire, band, r => r with { Services = [new BookingServiceLine(hire, 120)] }), Ct);
        Assert.Equal(small, any.Plan.Resources.Single().OwnerId);
        Assert.Equal(36m, any.Plan.PriceAmount);

        // Both rooms are now taken, including the large room's 15-minute clean-up.
        var none = await Assert.ThrowsAsync<DomainValidationException>(() =>
            engine.CreateAsync(world.Request(BookingWorld.At(16, 30), hire, band, r => r with { ResourceIds = [large] }), Ct));
        Assert.Equal("Booking.ResourceUnavailable", none.ReasonCode);
        var afterCleanup = await engine.CreateAsync(world.Request(BookingWorld.At(16, 45), hire, band, r => r with { ResourceIds = [large], Services = [new BookingServiceLine(hire, 60)] }), Ct);
        Assert.Equal(30m, afterCleanup.Plan.PriceAmount);
    }

    // ------------------------------------------------------------------ Concurrency

    [Fact]
    public async Task Twenty_simultaneous_bookings_of_one_stylist_produce_exactly_one_appointment()
    {
        var world = await BookingWorld.CreateAsync(Services, "Race Salon", Ct);
        var solo = await world.StaffAsync("Solo", Ct);
        var service = await world.ServiceAsync("Trim", 30, Ct, staffIds: [solo]);
        var customers = new List<long>();
        for (var i = 0; i < 20; i++)
        {
            customers.Add(await world.CustomerAsync("Racer " + i, Ct));
        }

        using var gate = new SemaphoreSlim(0);
        var attempts = customers.Select(async customer =>
        {
            using var scope = Services.CreateScope();
            var engine = BookingWorld.Engine(scope);
            await gate.WaitAsync(Ct);
            try
            {
                await engine.CreateAsync(world.Request(BookingWorld.At(11), service, customer, r => r with { StaffIds = [solo] }), Ct);
                return "booked";
            }
            catch (BookingConflictException conflict)
            {
                Assert.Equal("Staff", conflict.OwnerKind);
                Assert.Equal(solo, conflict.OwnerId);
                return "conflict";
            }
            catch (DomainValidationException refused) when (refused.ReasonCode == "Booking.StaffUnavailable")
            {
                // The advisory calendar check already saw the winning booking.
                return "conflict";
            }
        }).ToList();
        gate.Release(customers.Count);
        var outcomes = await Task.WhenAll(attempts);

        Assert.Equal(1, outcomes.Count(o => o == "booked"));
        Assert.Equal(19, outcomes.Count(o => o == "conflict"));
    }

    [Fact]
    public async Task The_database_lets_only_one_of_twenty_identical_plans_through_and_counts_pooled_units()
    {
        var world = await BookingWorld.CreateAsync(Services, "Race Pool", Ct);
        var solo = await world.StaffAsync("Solo", Ct);
        var poolType = await world.ResourceTypeAsync("Bike", pooled: true, Ct);
        var bikes = await world.ResourceAsync(poolType, "Bikes", 3, Ct);
        var service = await world.ServiceAsync("Ride", 60, Ct, staffIds: [solo], requirements:
            [new ServiceRequirement(RequirementKind.Resource, poolType, 1)]);
        var customer = await world.CustomerAsync("Rider", Ct);

        // The same plan, sent straight to the procedure twenty times at once: the advisory checks are bypassed.
        var span = new Domain.Booking.TimeRange(BookingWorld.At(13), BookingWorld.At(14));
        var staffPlan = Plan(span, [new PlannedAllocation(solo, 1, 1, span, span)], []);
        var staffOutcomes = await RaceAsync(world, staffPlan, customer, 20);
        Assert.Equal(1, staffOutcomes.Count(o => o == "booked"));
        Assert.Equal(19, staffOutcomes.Count(o => o == "Staff"));

        // A pool of three bikes: exactly three one-bike plans succeed, the rest find the pool full.
        var later = new Domain.Booking.TimeRange(BookingWorld.At(15), BookingWorld.At(16));
        var bikePlan = Plan(later, [], [new PlannedAllocation(bikes, 1, 1, later, later)]);
        var bikeOutcomes = await RaceAsync(world, bikePlan, customer, 20);
        Assert.Equal(3, bikeOutcomes.Count(o => o == "booked"));
        Assert.Equal(17, bikeOutcomes.Count(o => o == "Capacity"));

        AppointmentPlan Plan(Domain.Booking.TimeRange range, IReadOnlyList<PlannedAllocation> staff, IReadOnlyList<PlannedAllocation> resources) =>
            new(range.Start, range.End, "Europe/London", world.LocationId, null, 1, "Confirmed", null, 40m, 0, "GBP",
                [new PlannedService(1, service, "Ride", 0, 60, 0, 0, PricingMode.Fixed, 40m)], staff, resources);
    }

    private async Task<string[]> RaceAsync(BookingWorld world, AppointmentPlan plan, long customerId, int count)
    {
        using var gate = new SemaphoreSlim(0);
        var attempts = Enumerable.Range(0, count).Select(async _ =>
        {
            using var scope = Services.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IAppointmentRepository>();
            await gate.WaitAsync(Ct);
            try
            {
                await repository.CreateAsync(world.Request(plan.StartUtc, plan.Services[0].ServiceId, customerId), plan, false, Ct);
                return "booked";
            }
            catch (BookingConflictException conflict)
            {
                return conflict.OwnerKind;
            }
            catch (CapacityExceededException)
            {
                return "Capacity";
            }
        }).ToList();
        gate.Release(count);
        return await Task.WhenAll(attempts);
    }

    // ------------------------------------------------------------------ Changes, statuses and holds

    [Fact]
    public async Task Moving_resizing_and_cancelling_recheck_conflicts_and_respect_row_versions()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Moves", Ct);
        var solo = await world.StaffAsync("Solo", Ct);
        var service = await world.ServiceAsync("Massage", 60, Ct, staffIds: [solo]);
        var fay = await world.CustomerAsync("Fay", Ct);
        var gus = await world.CustomerAsync("Gus", Ct);

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope);
        var repository = scope.ServiceProvider.GetRequiredService<IAppointmentRepository>();
        var first = await engine.CreateAsync(world.Request(BookingWorld.At(9), service, fay), Ct);
        var second = await engine.CreateAsync(world.Request(BookingWorld.At(11), service, gus), Ct);
        var tenant = world.Owner.TenantId;
        var user = world.Owner.UserId;

        // Onto the other appointment: refused. Into free time: moved, and the staff member goes with it.
        await Assert.ThrowsAsync<DomainValidationException>(() => engine.RescheduleAsync(tenant, user, first.AppointmentId, first.RowVersion, BookingWorld.At(11, 30), cancellationToken: Ct));
        var moved = await engine.RescheduleAsync(tenant, user, first.AppointmentId, first.RowVersion, BookingWorld.At(14), cancellationToken: Ct);
        var afterMove = (await repository.GetAsync(tenant, first.AppointmentId, Ct))!;
        Assert.Equal(BookingWorld.At(14), afterMove.Appointment.StartUtc);
        Assert.Equal(solo, afterMove.Staff.Single().OwnerId);

        // A stale row version (the diary was showing the old position) fails cleanly.
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            engine.RescheduleAsync(tenant, user, first.AppointmentId, first.RowVersion, BookingWorld.At(15), cancellationToken: Ct));

        // Resize to 90 minutes; outside working hours is refused unless the receptionist books anyway.
        var resized = await engine.RescheduleAsync(tenant, user, first.AppointmentId, moved, BookingWorld.At(14), 90, cancellationToken: Ct);
        Assert.Equal(BookingWorld.At(15, 30), (await repository.GetAsync(tenant, first.AppointmentId, Ct))!.Appointment.EndUtc);
        var closed = await Assert.ThrowsAsync<DomainValidationException>(() =>
            engine.RescheduleAsync(tenant, user, first.AppointmentId, resized, BookingWorld.At(17), cancellationToken: Ct));
        Assert.Equal("Booking.StaffUnavailable", closed.ReasonCode);
        var anyway = await engine.RescheduleAsync(tenant, user, first.AppointmentId, resized, BookingWorld.At(17), ignoreWorkingHours: true, cancellationToken: Ct);

        // Cancelling frees the time at once; a cancelled appointment cannot change again.
        await engine.CancelAsync(tenant, user, second.AppointmentId, second.RowVersion, "Called to cancel", cancellationToken: Ct);
        var replacement = await engine.CreateAsync(world.Request(BookingWorld.At(11), service, fay), Ct);
        Assert.Equal(solo, replacement.Plan.Staff.Single().OwnerId);
        var transition = await Assert.ThrowsAsync<InvalidStatusTransitionException>(() =>
            engine.ChangeStatusAsync(tenant, user, second.AppointmentId, null, "Confirmed", cancellationToken: Ct));
        Assert.Equal("Cancelled", transition.From);
        var cancelledVersion = (await repository.GetAsync(tenant, second.AppointmentId, Ct))!.Appointment.RowVersion;
        await Assert.ThrowsAsync<DomainValidationException>(() => engine.RescheduleAsync(tenant, user, second.AppointmentId,
            cancelledVersion, BookingWorld.At(16), cancellationToken: Ct));

        // Status flow: checked in, in progress, completed; history keeps every step.
        var v1 = await engine.ChangeStatusAsync(tenant, user, first.AppointmentId, anyway, "CheckedIn", cancellationToken: Ct);
        var v2 = await engine.ChangeStatusAsync(tenant, user, first.AppointmentId, v1, "InProgress", cancellationToken: Ct);
        await engine.ChangeStatusAsync(tenant, user, first.AppointmentId, v2, "Completed", cancellationToken: Ct);
        var done = (await repository.GetAsync(tenant, first.AppointmentId, Ct))!;
        Assert.Equal(["Confirmed", "CheckedIn", "InProgress", "Completed"], done.History.Select(h => h.To));

        // The outbox has an event for each change.
        var events = await repository.ListPendingOutboxAsync(0, 100000, Ct);
        var mine = events.Where(e => e.TenantId == tenant && e.AggregateId == first.AppointmentId).Select(e => e.EventType).ToList();
        Assert.Equal(["AppointmentCreated", "AppointmentRescheduled", "AppointmentRescheduled", "AppointmentRescheduled",
            "AppointmentStatusChanged", "AppointmentStatusChanged", "AppointmentStatusChanged"], mine);
        Assert.Contains(events, e => e.AggregateId == second.AppointmentId && e.EventType == "AppointmentCancelled");
    }

    [Fact]
    public async Task A_reservation_holds_the_time_until_it_expires_and_then_cannot_be_confirmed_once_taken()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Holds", Ct);
        var solo = await world.StaffAsync("Solo", Ct);
        var service = await world.ServiceAsync("Session", 60, Ct, staffIds: [solo]);
        var payer = await world.CustomerAsync("Payer", Ct);
        var other = await world.CustomerAsync("Other", Ct);
        var tenant = world.Owner.TenantId;

        using var scope = Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAppointmentRepository>();
        var configuration = BookingConfiguration.Basic("Europe/London", "GBP");

        // A hold that expires 5 seconds from now (the engine's clock is set 14 minutes 55 seconds behind).
        var shortHold = BookingWorld.Engine(scope, configuration, new ShiftedClock(TimeSpan.FromSeconds(-(15 * 60 - 5))));
        var held = await shortHold.CreateAsync(world.Request(BookingWorld.At(10), service, payer, r => r with { AsReservation = true }), Ct);
        Assert.Equal("Reserved", held.Plan.StatusCode);

        var engine = BookingWorld.Engine(scope, configuration);
        await Assert.ThrowsAnyAsync<BookerException>(() => engine.CreateAsync(world.Request(BookingWorld.At(10), service, other), Ct));

        await Task.Delay(TimeSpan.FromSeconds(6), Ct);
        var taken = await engine.CreateAsync(world.Request(BookingWorld.At(10), service, other), Ct);
        Assert.Equal(solo, taken.Plan.Staff.Single().OwnerId);
        await Assert.ThrowsAsync<ReservationExpiredException>(() => engine.ConfirmReservationAsync(tenant, held.AppointmentId, Ct));

        Assert.True(await repository.ReleaseExpiredHoldsAsync(cancellationToken: Ct) >= 1);
        Assert.Equal("Cancelled", (await repository.GetAsync(tenant, held.AppointmentId, Ct))!.Appointment.StatusCode);

        // A reservation confirmed in time becomes a normal booking.
        var paid = await engine.CreateAsync(world.Request(BookingWorld.At(12), service, payer, r => r with { AsReservation = true }), Ct);
        await engine.ConfirmReservationAsync(tenant, paid.AppointmentId, Ct);
        var confirmed = (await repository.GetAsync(tenant, paid.AppointmentId, Ct))!;
        Assert.Equal("Confirmed", confirmed.Appointment.StatusCode);
        Assert.Null(confirmed.Appointment.HoldExpiresUtc);
    }

    [Fact]
    public async Task Group_sessions_take_places_up_to_capacity_even_when_requests_race()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Classes", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var pilates = await world.ServiceAsync("Pilates", 60, Ct, capacity: 3, staffIds: [coach]);
        var configuration = BookingConfiguration.Basic("Europe/London", "GBP") with { GroupSessions = true, DefaultGroupCapacity = 3, MaxGroupCapacity = 20 };

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope, configuration);
        var session = await engine.CreateAsync(world.Request(BookingWorld.At(15), pilates, 0, r => r with { Attendees = [] }), Ct);
        Assert.Equal(3, session.Plan.Capacity);

        var customers = new List<long>();
        for (var i = 0; i < 10; i++)
        {
            customers.Add(await world.CustomerAsync("Member " + i, Ct));
        }

        using var gate = new SemaphoreSlim(0);
        var attempts = customers.Select(async customer =>
        {
            using var inner = Services.CreateScope();
            var innerEngine = BookingWorld.Engine(inner, configuration);
            await gate.WaitAsync(Ct);
            try
            {
                await innerEngine.AddAttendeeAsync(world.Owner.TenantId, world.Owner.UserId, session.AppointmentId, new BookingAttendee(customer), cancellationToken: Ct);
                return true;
            }
            catch (CapacityExceededException)
            {
                return false;
            }
        }).ToList();
        gate.Release(customers.Count);
        var results = await Task.WhenAll(attempts);

        Assert.Equal(3, results.Count(r => r));
        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, session.AppointmentId, Ct))!;
        Assert.Equal(3, stored.ActiveAttendees.Count());
        Assert.Single(stored.Attendees, a => a.IsPrimary);
    }

    // ------------------------------------------------------------------ Availability, guards and tenancy

    [Fact]
    public async Task Free_times_follow_hours_breaks_time_off_and_bookings()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Slots", Ct);
        var solo = await world.StaffAsync("Solo", Ct, 9, 13, new WeeklyInterval(1, new TimeOnly(11, 0), new TimeOnly(11, 30), IntervalKind.Break));
        var service = await world.ServiceAsync("Hour", 60, Ct, staffIds: [solo]);
        var customer = await world.CustomerAsync("Slot Seeker", Ct);

        using var scope = Services.CreateScope();
        var availability = BookingWorld.Availability(scope);
        var request = world.Request(BookingWorld.At(0), service, customer);

        // Monday 09:00–13:00 with a break at 11:00–11:30, on a 15-minute grid: 09:00–10:00 and 11:30–12:00 starts.
        var slots = await availability.FindSlotsAsync(request, BookingWorld.Day, BookingWorld.Day, Ct);
        Assert.Equal(
            [BookingWorld.At(9), BookingWorld.At(9, 15), BookingWorld.At(9, 30), BookingWorld.At(9, 45), BookingWorld.At(10),
             BookingWorld.At(11, 30), BookingWorld.At(11, 45), BookingWorld.At(12)],
            slots.Select(s => s.StartUtc));
        Assert.All(slots, s => Assert.Equal([solo], s.StaffIds));

        await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(9, 30), service, customer), Ct);
        using (var setup = Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<IStaffRepository>().AddTimeOffAsync(world.Actor, solo, BookingWorld.At(12), BookingWorld.At(13),
                TimeOffKind.TimeOff, null, Ct);
        }

        using var fresh = Services.CreateScope();
        var after = await BookingWorld.Availability(fresh).FindSlotsAsync(request, BookingWorld.Day, BookingWorld.Day, Ct);
        Assert.Empty(after);

        // Tuesday has no break and no bookings.
        var tuesday = await availability.FindSlotsAsync(request, BookingWorld.Day.AddDays(1), BookingWorld.Day.AddDays(1), Ct);
        Assert.Equal(13, tuesday.Count);
    }

    [Fact]
    public async Task Command_guards_run_inside_the_booking_transaction()
    {
        var world = await BookingWorld.CreateAsync(Services, "Engine Guards", Ct);
        var solo = await world.StaffAsync("Solo", Ct);
        var service = await world.ServiceAsync("Hour", 60, Ct, staffIds: [solo]);
        var customer = await world.CustomerAsync("Guarded", Ct);

        using var scope = Services.CreateScope();
        var refusing = new RecordingGuard(refuseAfter: true);
        var engine = Guarded(scope, refusing);
        await Assert.ThrowsAsync<DomainValidationException>(() => engine.CreateAsync(world.Request(BookingWorld.At(9), service, customer), Ct));
        Assert.NotNull(refusing.AppointmentId);

        // The refused booking was rolled back: its time is still free and the appointment does not exist.
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(world.Owner.TenantId, refusing.AppointmentId!.Value, Ct));
        var accepting = new RecordingGuard(refuseAfter: false);
        var ok = await Guarded(scope, accepting)
            .CreateAsync(world.Request(BookingWorld.At(9), service, customer), Ct);
        Assert.Equal(ok.AppointmentId, accepting.AppointmentId);
        Assert.Equal(BookingOperation.Create, accepting.Operation);
    }

    private static AppointmentBookingService Guarded(IServiceScope scope, IBookingCommandGuard guard)
    {
        var sp = scope.ServiceProvider;
        return new AppointmentBookingService(sp.GetRequiredService<IBookingConfigurationProvider>(), sp.GetRequiredService<BookingPlanner>(),
            sp.GetRequiredService<IAppointmentRepository>(), sp.GetRequiredService<IAppointmentStatusRepository>(), sp.GetRequiredService<ICustomFieldRepository>(),
            sp.GetRequiredService<Booker.Application.Abstractions.IUnitOfWork>(), [guard], TimeProvider.System);
    }

    private sealed class RecordingGuard(bool refuseAfter) : IBookingCommandGuard
    {
        public long? AppointmentId { get; private set; }

        public BookingOperation? Operation { get; private set; }

        public Task BeforePersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default)
        {
            Operation = context.Operation;
            return Task.CompletedTask;
        }

        public Task AfterPersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default)
        {
            AppointmentId = context.AppointmentId;
            return refuseAfter ? throw new DomainValidationException("Test.QuotaReached") : Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Another_business_cannot_book_read_or_change_through_ids_it_does_not_own()
    {
        var victim = await BookingWorld.CreateAsync(Services, "Victim Salon", Ct);
        var victimStaff = await victim.StaffAsync("Victim Stylist", Ct);
        var victimService = await victim.ServiceAsync("Victim Cut", 30, Ct, staffIds: [victimStaff]);
        var victimCustomer = await victim.CustomerAsync("Victim Customer", Ct);
        var attacker = await BookingWorld.CreateAsync(Services, "Attacker Salon", Ct);
        var attackerStaff = await attacker.StaffAsync("Attacker Stylist", Ct);
        var attackerService = await attacker.ServiceAsync("Attacker Cut", 30, Ct, staffIds: [attackerStaff]);
        var attackerCustomer = await attacker.CustomerAsync("Attacker Customer", Ct);

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope);
        var repository = scope.ServiceProvider.GetRequiredService<IAppointmentRepository>();
        var booked = await engine.CreateAsync(victim.Request(BookingWorld.At(10), victimService, victimCustomer), Ct);

        // The attacker's business with the victim's service, staff or customer.
        await Assert.ThrowsAsync<NotFoundException>(() => engine.CreateAsync(attacker.Request(BookingWorld.At(10), victimService, attackerCustomer), Ct));
        await Assert.ThrowsAnyAsync<BookerException>(() => engine.CreateAsync(attacker.Request(BookingWorld.At(10), attackerService, attackerCustomer, r => r with { StaffIds = [victimStaff] }), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => engine.CreateAsync(attacker.Request(BookingWorld.At(10), attackerService, victimCustomer), Ct));

        // A plan naming the victim's staff, sent straight to the procedure, is refused by the database.
        var span = new Domain.Booking.TimeRange(BookingWorld.At(12), BookingWorld.At(12, 30));
        var plan = new AppointmentPlan(span.Start, span.End, "Europe/London", null, null, 1, "Confirmed", null, 10m, 0, "GBP",
            [new PlannedService(1, attackerService, "x", 0, 30, 0, 0, PricingMode.Fixed, 10m)], [new PlannedAllocation(victimStaff, 1, 1, span, span)], []);
        await Assert.ThrowsAsync<NotFoundException>(() => repository.CreateAsync(attacker.Request(span.Start, attackerService, attackerCustomer), plan, false, Ct));

        // The victim's appointment cannot be read, moved, cancelled or joined from the attacker's business.
        Assert.Null(await repository.GetAsync(attacker.Owner.TenantId, booked.AppointmentId, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => engine.RescheduleAsync(attacker.Owner.TenantId, attacker.Owner.UserId, booked.AppointmentId, booked.RowVersion, BookingWorld.At(15), cancellationToken: Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => engine.CancelAsync(attacker.Owner.TenantId, attacker.Owner.UserId, booked.AppointmentId, null, cancellationToken: Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => repository.AddAttendeeAsync(attacker.Owner.TenantId, attacker.Owner.UserId, booked.AppointmentId, new BookingAttendee(attackerCustomer), Ct));

        // A member of the attacker's business acting in the victim's business.
        await Assert.ThrowsAsync<TenantAccessDeniedException>(() => engine.CancelAsync(victim.Owner.TenantId, attacker.Owner.UserId, booked.AppointmentId, null, cancellationToken: Ct));
        Assert.Equal("Confirmed", (await repository.GetAsync(victim.Owner.TenantId, booked.AppointmentId, Ct))!.Appointment.StatusCode);
    }
}
