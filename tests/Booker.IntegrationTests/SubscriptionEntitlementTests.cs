using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Entitlements;
using Booker.Application.Management;
using Booker.Application.PublicBooking;
using Booker.Application.Templates;
using Booker.Domain.Booking;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 9 acceptance: plan restrictions are enforced on the server, in the same transaction as the change; the
/// monthly quota holds under concurrency; capabilities the plan does not include are switched off before the
/// engine sees the configuration; a downgrade keeps every record.
/// </summary>
public sealed class SubscriptionEntitlementTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    [Fact]
    public async Task A_new_business_starts_on_the_default_plan_with_its_features_and_limits()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Plan Default", planCode: null);
        using var scope = Services.CreateScope();
        var entitlements = scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>();
        var set = await entitlements.GetAsync(owner.TenantId, Ct);

        Assert.Equal("Free", set.PlanCode);
        Assert.False(set.IsFallback);
        Assert.Equal(SubscriptionStatus.Active, set.StatusCode);
        Assert.Equal(1, set.Limit(FeatureKeys.MaximumStaff));
        Assert.Equal(50, set.Limit(FeatureKeys.MonthlyAppointments));
        Assert.Equal(1, set.Limit(FeatureKeys.MaximumLocations));
        Assert.Equal(1, set.Limit(FeatureKeys.MaximumBookableResources));
        Assert.True(set.IsEnabled(FeatureKeys.PublicOnlineBooking));
        Assert.False(set.IsEnabled(FeatureKeys.AllDiaryViews));
        Assert.False(set.IsEnabled("RecurringAppointments"));
        Assert.False(set.IsEnabled("NoSuchFeature"));

        var usage = await entitlements.GetUsageAsync(owner.TenantId, Ct);
        Assert.Equal(new DateOnly(usage.PeriodStartLocalDate.Year, usage.PeriodStartLocalDate.Month, 1), usage.PeriodStartLocalDate);
        Assert.All(usage.Items, i => Assert.Equal(0, i.Used));
        Assert.Empty(usage.OverLimits);

        await scope.ServiceProvider.GetRequiredService<SubscriptionService>().ChangePlanAsync(new SubscriptionChange(owner.TenantId, "Standard"), Ct);
        set = await entitlements.GetAsync(owner.TenantId, Ct);
        Assert.Equal("Standard", set.PlanCode);
        Assert.Equal(5, set.Limit(FeatureKeys.MaximumStaff));
        Assert.Null(set.Limit(FeatureKeys.MonthlyAppointments));
        Assert.True(set.IsEnabled(FeatureKeys.AllDiaryViews));
    }

    [Fact]
    public async Task Capabilities_the_plan_does_not_include_are_switched_off_before_the_engine_sees_them()
    {
        // A class business on the default plan: no group sessions, and its studio rooms (booked with staff) are off too.
        var classes = await IndustryAsync("YogaStudios", "Plan Classes");
        var resolved = await ResolveAsync(classes.TenantId);
        Assert.False(resolved.IsEnabled("GroupSessions"));
        Assert.False(resolved.IsEnabled("ResourceAllocation"));
        Assert.True(resolved.IsEnabled("StaffAllocation"));
        BookingConfiguration engine;
        using (var scope = Services.CreateScope())
        {
            engine = await scope.ServiceProvider.GetRequiredService<IBookingConfigurationProvider>().GetAsync(classes.TenantId, Ct);
        }

        Assert.False(engine.GroupSessions);
        Assert.Equal(AllocationMode.None, engine.ResourceMode);

        // A photographer's studio keeps its one room as the diary column (staff are optional there).
        var studio = await IndustryAsync("Photographers", "Plan Studio");
        Assert.True((await ResolveAsync(studio.TenantId)).IsEnabled("ResourceAllocation"));
        Assert.False((await ResolveAsync(studio.TenantId)).IsEnabled("Deposits"));

        // On a plan that includes them, they come back at once.
        await ChangePlanAsync(classes.TenantId, "Standard");
        resolved = await ResolveAsync(classes.TenantId);
        Assert.True(resolved.IsEnabled("GroupSessions"));
        Assert.True(resolved.IsEnabled("ResourceAllocation"));
        await ChangePlanAsync(studio.TenantId, "Standard");
        Assert.True((await ResolveAsync(studio.TenantId)).IsEnabled("Deposits"));
    }

    [Fact]
    public async Task An_override_gives_one_business_a_feature_until_it_expires_or_is_removed()
    {
        var owner = await IndustryAsync("Hairdressers", "Plan Override");
        Assert.False((await ResolveAsync(owner.TenantId)).IsEnabled("Recurrence"));
        using var scope = Services.CreateScope();
        var subscriptions = scope.ServiceProvider.GetRequiredService<SubscriptionService>();
        var entitlements = scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>();

        await subscriptions.SaveOverrideAsync(new EntitlementOverride(owner.TenantId, "RecurringAppointments", true, null, "Goodwill"), Ct);
        Assert.True((await ResolveAsync(owner.TenantId)).IsEnabled("Recurrence"));
        Assert.True((await entitlements.GetAsync(owner.TenantId, Ct)).Features["RecurringAppointments"].IsOverride);

        await subscriptions.SaveOverrideAsync(new EntitlementOverride(owner.TenantId, "RecurringAppointments", true, null, "Expired", DateTime.UtcNow.AddMinutes(-1)), Ct);
        Assert.False((await ResolveAsync(owner.TenantId)).IsEnabled("Recurrence"));

        await subscriptions.SaveOverrideAsync(new EntitlementOverride(owner.TenantId, FeatureKeys.MaximumStaff, null, null, "Unlimited staff"), Ct);
        Assert.Null((await entitlements.GetAsync(owner.TenantId, Ct)).Limit(FeatureKeys.MaximumStaff));
        await subscriptions.DeleteOverrideAsync(owner.TenantId, FeatureKeys.MaximumStaff, null, Ct);
        Assert.Equal(1, (await entitlements.GetAsync(owner.TenantId, Ct)).Limit(FeatureKeys.MaximumStaff));

        // A value of the wrong kind, or without a reason, is refused.
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            subscriptions.SaveOverrideAsync(new EntitlementOverride(owner.TenantId, FeatureKeys.MaximumStaff, true, null, "Wrong kind"), Ct));
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            subscriptions.SaveOverrideAsync(new EntitlementOverride(owner.TenantId, "RecurringAppointments", true, null, " "), Ct));
    }

    [Fact]
    public async Task Fifty_of_sixty_simultaneous_bookings_succeed_against_a_limit_of_fifty()
    {
        var world = await BookingWorld.CreateAsync(Services, "Plan Quota Race", Ct);
        var staffId = await world.StaffAsync("Sam", Ct, fromHour: 6, toHour: 22);
        var service = await world.ServiceAsync("Short", 15, Ct, staffIds: [staffId]);
        var customer = await world.CustomerAsync("Casey", Ct);
        await OverrideAsync(world.Owner.TenantId, FeatureKeys.MonthlyAppointments, 50);
        using (var setup = Services.CreateScope())
        {
            await setup.ServiceProvider.GetRequiredService<ILocationRepository>()
                .ReplaceOpeningHoursAsync(world.Actor, world.LocationId, BookingWorld.EveryDay(6, 22), Ct);
        }

        // Sixty different free times, booked at the same moment, each in its own request.
        var starts = Enumerable.Range(0, 60).Select(i => BookingWorld.At(7 + (i / 4), (i % 4) * 15)).ToList();
        var results = await Task.WhenAll(starts.Select(async start =>
        {
            using var scope = Services.CreateScope();
            try
            {
                await BookingWorld.Engine(scope).CreateAsync(world.Request(start, service, customer), Ct);
                return "Booked";
            }
            catch (DomainValidationException exception)
            {
                return exception.ReasonCode;
            }
        }));

        Assert.True(results.Count(r => r == "Booked") == 50, string.Join(", ", results.GroupBy(r => r).Select(g => g.Key + "=" + g.Count())));
        Assert.Equal(10, results.Count(r => r == "Subscription.LimitReached.MonthlyAppointments"));
        using var check = Services.CreateScope();
        var usage = await check.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>().GetUsageAsync(world.Owner.TenantId, Ct);
        Assert.Equal(50, usage[FeatureKeys.MonthlyAppointments]!.Used);
        Assert.True(usage[FeatureKeys.MonthlyAppointments]!.IsAtLimit);
    }

    [Fact]
    public async Task Only_new_appointment_records_count_and_cancelling_gives_nothing_back()
    {
        var world = await BookingWorld.CreateAsync(Services, "Plan Quota Rules", Ct);
        var staffId = await world.StaffAsync("Sam", Ct);
        var service = await world.ServiceAsync("Cut", 30, Ct, staffIds: [staffId]);
        var customer = await world.CustomerAsync("Casey", Ct);
        var tenant = world.Owner.TenantId;
        await OverrideAsync(tenant, FeatureKeys.MonthlyAppointments, 3);

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope);
        var first = await engine.CreateAsync(world.Request(BookingWorld.At(9), service, customer), Ct);
        Assert.Equal(1, await UsedAsync(tenant));

        // Moving, resizing and cancelling are not new appointments.
        var moved = await engine.RescheduleAsync(tenant, world.Owner.UserId, first.AppointmentId, first.RowVersion, BookingWorld.At(10), cancellationToken: Ct);
        await engine.RescheduleAsync(tenant, world.Owner.UserId, first.AppointmentId, moved, BookingWorld.At(10), 45, cancellationToken: Ct);
        await engine.CancelAsync(tenant, world.Owner.UserId, first.AppointmentId, null, cancellationToken: Ct);
        Assert.Equal(1, await UsedAsync(tenant));

        // A payment reservation counts only once it is confirmed; one that is released never counts.
        var held = await engine.CreateAsync(world.Request(BookingWorld.At(11), service, customer, r => r with { AsReservation = true }), Ct);
        var dropped = await engine.CreateAsync(world.Request(BookingWorld.At(12), service, customer, r => r with { AsReservation = true }), Ct);
        Assert.Equal(1, await UsedAsync(tenant));
        await engine.ConfirmReservationAsync(tenant, held.AppointmentId, Ct);
        await engine.ReleaseReservationAsync(tenant, dropped.AppointmentId, Ct);
        Assert.Equal(2, await UsedAsync(tenant));

        await engine.CreateAsync(world.Request(BookingWorld.At(13), service, customer), Ct);
        var refused = await Assert.ThrowsAsync<DomainValidationException>(() => engine.CreateAsync(world.Request(BookingWorld.At(14), service, customer), Ct));
        Assert.Equal("Subscription.LimitReached.MonthlyAppointments", refused.ReasonCode);
        Assert.Equal(3, await UsedAsync(tenant));

        // A reservation is never refused for the quota, but its confirmation is once the month is full.
        var late = await engine.CreateAsync(world.Request(BookingWorld.At(15), service, customer, r => r with { AsReservation = true }), Ct);
        Assert.Equal("Subscription.LimitReached.MonthlyAppointments",
            (await Assert.ThrowsAsync<DomainValidationException>(() => engine.ConfirmReservationAsync(tenant, late.AppointmentId, Ct))).ReasonCode);
    }

    [Fact]
    public async Task A_group_session_counts_once_however_many_join_it()
    {
        var world = await BookingWorld.CreateAsync(Services, "Plan Quota Group", Ct);
        var coach = await world.StaffAsync("Coach", Ct);
        var pilates = await world.ServiceAsync("Pilates", 60, Ct, capacity: 10, staffIds: [coach]);
        var tenant = world.Owner.TenantId;
        var configuration = BookingConfiguration.Basic("Europe/London", "GBP") with { GroupSessions = true, DefaultGroupCapacity = 10, MaxGroupCapacity = 20 };

        using var scope = Services.CreateScope();
        var engine = BookingWorld.Engine(scope, configuration);
        var session = await engine.CreateAsync(world.Request(BookingWorld.At(10), pilates, 0, r => r with { Attendees = [] }), Ct);
        for (var i = 0; i < 4; i++)
        {
            await engine.AddAttendeeAsync(tenant, world.Owner.UserId, session.AppointmentId, new BookingAttendee(await world.CustomerAsync("Member " + i, Ct)), cancellationToken: Ct);
        }

        Assert.Equal(1, await UsedAsync(tenant));
    }

    [Fact]
    public async Task Staff_locations_and_resources_stop_at_the_plan_limits_even_when_added_at_once()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Plan Limits", planCode: null);
        var actor = new Actor(owner.TenantId, owner.UserId);
        using var scope = Services.CreateScope();
        var staff = scope.ServiceProvider.GetRequiredService<IStaffRepository>();
        var locations = scope.ServiceProvider.GetRequiredService<ILocationRepository>();
        var resources = scope.ServiceProvider.GetRequiredService<IResourceRepository>();

        // Five bookable staff added at the same moment: one fits.
        var attempts = await Task.WhenAll(Enumerable.Range(0, 5).Select(async i =>
        {
            using var own = Services.CreateScope();
            try
            {
                await own.ServiceProvider.GetRequiredService<IStaffRepository>().CreateAsync(actor, new StaffInput("Racer " + i, null, null, "blue", true, i, null), Ct);
                return "Added";
            }
            catch (DomainValidationException exception)
            {
                return exception.ReasonCode;
            }
        }));
        Assert.Single(attempts, a => a == "Added");
        Assert.Equal(4, attempts.Count(a => a == "Subscription.LimitReached.MaximumStaff"));

        // Someone who is not bookable can be added, but not made bookable.
        var helper = await staff.CreateAsync(actor, new StaffInput("Helper", null, null, "teal", false, 9, null), Ct);
        var helperRow = (await staff.ListAsync(owner.TenantId, cancellationToken: Ct)).Single(s => s.StaffId == helper);
        Assert.Equal("Subscription.LimitReached.MaximumStaff", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            staff.UpdateAsync(actor, helper, helperRow.RowVersion, new StaffInput("Helper", null, null, "teal", true, 9, null), Ct))).ReasonCode);

        var main = await locations.CreateAsync(actor, new LocationInput("Main", "Europe/London", null, 0, null), Ct);
        Assert.Equal("Subscription.LimitReached.MaximumLocations", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            locations.CreateAsync(actor, new LocationInput("Second", "Europe/London", null, 1, null), Ct))).ReasonCode);

        var type = await resources.CreateTypeAsync(actor, "Room", "Room", false, 1, Ct);
        await resources.CreateAsync(actor, new ResourceInput(type, main, "Room 1", 1, "teal", true, 0), Ct);
        Assert.Equal("Subscription.LimitReached.MaximumBookableResources", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            resources.CreateAsync(actor, new ResourceInput(type, main, "Room 2", 1, "teal", true, 1), Ct))).ReasonCode);
        await resources.CreateAsync(actor, new ResourceInput(type, main, "Spare room", 1, "teal", false, 2), Ct);

        var usage = await scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>().GetUsageAsync(owner.TenantId, Ct);
        Assert.All(FeatureKeys.CountLimits, k => Assert.True(usage[k]!.IsAtLimit && !usage[k]!.IsOver, k));
    }

    [Fact]
    public async Task A_downgrade_keeps_every_record_and_leaves_the_first_staff_and_resources_bookable()
    {
        var world = await BookingWorld.CreateAsync(Services, "Plan Downgrade", Ct);
        var tenant = world.Owner.TenantId;
        var first = await world.StaffAsync("First", Ct);
        var second = await world.StaffAsync("Second", Ct);
        var third = await world.StaffAsync("Third", Ct);
        var service = await world.ServiceAsync("Cut", 30, Ct, staffIds: [first, second, third]);
        var customer = await world.CustomerAsync("Casey", Ct);
        var type = await world.ResourceTypeAsync("Room", pooled: false, Ct);
        await world.ResourceAsync(type, "Room A", 1, Ct);
        await world.ResourceAsync(type, "Room B", 1, Ct);
        long booked;
        using (var scope = Services.CreateScope())
        {
            booked = (await BookingWorld.Engine(scope).CreateAsync(world.Request(BookingWorld.At(10), service, customer, r => r with { StaffIds = [third] }), Ct)).AppointmentId;
            await scope.ServiceProvider.GetRequiredService<ILocationRepository>().CreateAsync(world.Actor, new LocationInput("Second site", "Europe/London", null, 1, null), Ct);
        }

        IReadOnlyDictionary<string, int> changed;
        using (var scope = Services.CreateScope())
        {
            changed = await scope.ServiceProvider.GetRequiredService<SubscriptionService>().ChangePlanAsync(
                new SubscriptionChange(tenant, "Free", ActorUserId: world.Owner.UserId), Ct);
        }

        Assert.Equal(2, changed[FeatureKeys.MaximumStaff]);
        Assert.Equal(1, changed[FeatureKeys.MaximumBookableResources]);

        using var check = Services.CreateScope();
        var staff = await check.ServiceProvider.GetRequiredService<IStaffRepository>().ListAsync(tenant, cancellationToken: Ct);
        Assert.Equal(3, staff.Count);
        Assert.All(staff, s => Assert.True(s.IsActive));
        Assert.Equal(["First"], staff.Where(s => s.IsBookable).Select(s => s.DisplayName));
        var rooms = await check.ServiceProvider.GetRequiredService<IResourceRepository>().ListAsync(tenant, cancellationToken: Ct);
        Assert.Equal(2, rooms.Count);
        Assert.Equal(["Room A"], rooms.Where(r => r.IsBookable).Select(r => r.Name));
        Assert.Equal(2, (await check.ServiceProvider.GetRequiredService<ILocationRepository>().ListAsync(tenant, cancellationToken: Ct)).Count);

        // The appointment with a staff member who is no longer bookable stays as it was.
        var appointment = (await check.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(tenant, booked, Ct))!;
        Assert.Equal("Confirmed", appointment.Appointment.StatusCode);
        Assert.Equal(third, Assert.Single(appointment.Staff).OwnerId);

        // Locations over the limit keep working, shown as a remediation; another cannot be added.
        var usage = await check.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>().GetUsageAsync(tenant, Ct);
        Assert.Equal([FeatureKeys.MaximumLocations], usage.OverLimits.Select(o => o.FeatureKey));
        await Assert.ThrowsAsync<DomainValidationException>(() => check.ServiceProvider.GetRequiredService<ILocationRepository>()
            .CreateAsync(world.Actor, new LocationInput("Third site", "Europe/London", null, 2, null), Ct));

        // Upgrading again lets the owner make them bookable; nothing was lost.
        await ChangePlanAsync(tenant, "Standard");
        var repository = check.ServiceProvider.GetRequiredService<IStaffRepository>();
        var thirdRow = (await repository.ListAsync(tenant, cancellationToken: Ct)).Single(s => s.StaffId == third);
        await repository.UpdateAsync(world.Actor, third, thirdRow.RowVersion, new StaffInput("Third", null, null, "blue", true, 0, null), Ct);
    }

    [Fact]
    public async Task A_lapsed_subscription_falls_back_to_the_default_plan_after_its_grace_period()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Plan Grace", planCode: null);
        using var scope = Services.CreateScope();
        var subscriptions = scope.ServiceProvider.GetRequiredService<SubscriptionService>();
        var entitlements = scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>();

        await subscriptions.ChangePlanAsync(new SubscriptionChange(owner.TenantId, "Standard", SubscriptionStatus.PastDue), Ct);
        Assert.Equal("Standard", (await entitlements.GetAsync(owner.TenantId, Ct)).PlanCode);

        await subscriptions.ChangePlanAsync(new SubscriptionChange(owner.TenantId, "Standard", SubscriptionStatus.GracePeriod, GraceEndsUtc: DateTime.UtcNow.AddDays(14)), Ct);
        var grace = await entitlements.GetAsync(owner.TenantId, Ct);
        Assert.Equal("Standard", grace.PlanCode);
        Assert.NotNull(grace.GraceEndsUtc);

        await subscriptions.ChangePlanAsync(new SubscriptionChange(owner.TenantId, "Standard", SubscriptionStatus.GracePeriod, GraceEndsUtc: DateTime.UtcNow.AddMinutes(-1)), Ct);
        var lapsed = await entitlements.GetAsync(owner.TenantId, Ct);
        Assert.Equal("Free", lapsed.PlanCode);
        Assert.True(lapsed.IsFallback);

        await subscriptions.ChangePlanAsync(new SubscriptionChange(owner.TenantId, "Professional", SubscriptionStatus.Canceled), Ct);
        Assert.Equal("Free", (await entitlements.GetAsync(owner.TenantId, Ct)).PlanCode);
        await Assert.ThrowsAsync<NotFoundException>(() => subscriptions.ChangePlanAsync(new SubscriptionChange(owner.TenantId, "Platinum"), Ct));
    }

    [Fact]
    public async Task Online_booking_is_a_plan_feature_like_any_other()
    {
        var owner = await IndustryAsync("Hairdressers", "Plan Public");
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        Assert.Equal(owner.TenantId, (await booking.FindBusinessAsync(owner.Slug, Ct)).TenantId);

        await scope.ServiceProvider.GetRequiredService<SubscriptionService>().SaveOverrideAsync(
            new EntitlementOverride(owner.TenantId, FeatureKeys.PublicOnlineBooking, false, null, "Suspended for review"), Ct);
        await Assert.ThrowsAsync<NotFoundException>(() => booking.FindBusinessAsync(owner.Slug, Ct));
    }

    private async Task<TestOwner> IndustryAsync(string industryCode, string name)
    {
        var owner = await TestData.CreateOwnerAsync(Services, name, planCode: null);
        using var scope = Services.CreateScope();
        var industry = (await scope.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(Ct)).Single(i => i.Code == industryCode);
        await scope.ServiceProvider.GetRequiredService<TenantConfigurationService>().ApplyIndustryAsync(owner.TenantId, owner.UserId, industry.IndustryId, Ct);
        return owner;
    }

    private async Task<ResolvedConfiguration> ResolveAsync(int tenantId)
    {
        using var scope = Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ConfigurationResolver>().ResolveAsync(tenantId, Ct))!;
    }

    private async Task ChangePlanAsync(int tenantId, string planCode)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SubscriptionService>().ChangePlanAsync(new SubscriptionChange(tenantId, planCode), Ct);
    }

    private async Task OverrideAsync(int tenantId, string featureKey, int limit)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SubscriptionService>().SaveOverrideAsync(
            new EntitlementOverride(tenantId, featureKey, null, limit, "Test limit"), Ct);
    }

    private async Task<int> UsedAsync(int tenantId)
    {
        using var scope = Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ISubscriptionEntitlementService>().GetUsageAsync(tenantId, Ct))[FeatureKeys.MonthlyAppointments]!.Used;
    }
}
