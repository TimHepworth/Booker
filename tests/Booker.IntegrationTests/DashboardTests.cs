using System.Net;
using Booker.Application.Booking;
using Booker.Application.Dashboard;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>Phase 13: the business dashboard is calculated from the business's own data (spec §33).</summary>
public sealed class DashboardTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    /// <summary>A clock at 08:00 London on <see cref="BookingWorld.Day"/> (a Monday).</summary>
    private static ShiftedClock MorningOfDay() => new(BookingWorld.At(8) - DateTime.UtcNow);

    [Fact]
    public async Task Today_upcoming_pending_cancellations_staff_and_utilisation_come_from_real_appointments()
    {
        var world = await BookingWorld.CreateAsync(Services, "Dashboard Salon", Ct);
        var anna = await world.StaffAsync("Anna", Ct);
        var ben = await world.StaffAsync("Ben", Ct, breaks: new WeeklyInterval(1, new TimeOnly(12, 0), new TimeOnly(13, 0), IntervalKind.Break));
        var cut = await world.ServiceAsync("Cut", 60, Ct, staffIds: [anna, ben]);
        var alice = await world.CustomerAsync("Alice", Ct);
        var bob = await world.CustomerAsync("Bob", Ct);
        var cara = await world.CustomerAsync("Cara", Ct);
        var dan = await world.CustomerAsync("Dan", Ct);

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IStaffRepository>()
            .AddTimeOffAsync(world.Actor, ben, BookingWorld.At(14), BookingWorld.At(17), TimeOffKind.TimeOff, null, Ct);
        var engine = BookingWorld.Engine(scope);
        var first = await engine.CreateAsync(world.Request(BookingWorld.At(10), cut, alice) with { StaffIds = [anna] }, Ct);
        var second = await engine.CreateAsync(world.Request(BookingWorld.At(11), cut, bob) with { StaffIds = [ben] }, Ct);
        await engine.ChangeStatusAsync(world.Owner.TenantId, world.Owner.UserId, second.AppointmentId, second.RowVersion, "Pending", cancellationToken: Ct);
        var third = await engine.CreateAsync(world.Request(BookingWorld.At(15), cut, cara) with { StaffIds = [anna] }, Ct);
        await engine.CancelAsync(world.Owner.TenantId, world.Owner.UserId, third.AppointmentId, third.RowVersion, "Changed plans", cancellationToken: Ct);
        await engine.CreateAsync(world.Request(BookingWorld.At(10, dayOffset: 2), cut, dan), Ct);

        var dashboard = ActivatorUtilities.CreateInstance<DashboardService>(scope.ServiceProvider, (TimeProvider)MorningOfDay());
        var summary = await dashboard.GetAsync(world.Owner.TenantId, "Europe/London", Ct);

        Assert.Equal(BookingWorld.Day, summary.LocalDate);
        Assert.Equal(2, summary.Counters.TodayCount);
        Assert.Equal(2, summary.Counters.TodayRemaining);
        Assert.Equal(0, summary.Counters.TodayCompleted);
        Assert.Equal(1, summary.Counters.UpcomingCount);
        Assert.Equal(1, summary.Counters.PendingCount);
        Assert.Equal(1, summary.Counters.CancelledToday);
        Assert.Equal(["Alice", "Bob"], summary.Today.Select(a => a.CustomerName));
        Assert.Equal("Anna", summary.Today[0].StaffNames);
        Assert.Equal("Cut", summary.Today[0].ServiceName);
        Assert.Equal(second.AppointmentId, Assert.Single(summary.Pending).AppointmentId);

        // Anna works 09:00-17:00 (480 min) with one hour booked; Ben's 480 min lose a one-hour break and three hours off.
        var annaToday = summary.StaffWorkingToday.Single(s => s.StaffId == anna);
        Assert.Equal((480, 60, 1, false), (annaToday.WorkingMinutes, annaToday.BookedMinutes, annaToday.AppointmentCount, annaToday.HasTimeOff));
        var benToday = summary.StaffWorkingToday.Single(s => s.StaffId == ben);
        Assert.Equal((240, 60, 1, true), (benToday.WorkingMinutes, benToday.BookedMinutes, benToday.AppointmentCount, benToday.HasTimeOff));
        Assert.Equal(25, benToday.UtilisationPercent);
        Assert.Equal(17, summary.UtilisationPercent); // 120 of 720 minutes

        Assert.Contains(summary.Activity, e => e.AppointmentId == third.AppointmentId && e.ToStatusCode == "Cancelled");
        Assert.Contains(summary.Activity, e => e.AppointmentId == first.AppointmentId && e.FromStatusCode is null);

        // Another business sees none of it.
        var other = await TestData.CreateOwnerAsync(Services, "Dashboard Neighbour");
        var empty = await dashboard.GetAsync(other.TenantId, "Europe/London", Ct);
        Assert.Equal(0, empty.Counters.TodayCount + empty.Counters.UpcomingCount + empty.Counters.PendingCount + empty.Counters.CancelledToday);
        Assert.Empty(empty.Today);
        Assert.Empty(empty.Activity);
        Assert.Empty(empty.StaffWorkingToday);
        Assert.Null(empty.UtilisationPercent);
    }

    [Fact]
    public void Utilisation_is_left_empty_when_nobody_works_and_never_exceeds_the_working_time()
    {
        var day = new DateOnly(2030, 6, 3);
        var start = BookingWorld.At(0);
        var end = BookingWorld.At(0, dayOffset: 1);
        var data = new DashboardData(new DashboardCounters(0, 0, 0, 0, 0, 0, 0, 0), [], [], [new DashboardStaffRow(1, "Sam", true), new DashboardStaffRow(2, "Off", true)],
            [new DashboardAvailabilityRow(1, new TimeOnly(9, 0), new TimeOnly(10, 0), "Working")], [new DashboardInterval(2, start, end)],
            [new DashboardStaffBooking(1, 10, BookingWorld.At(9), BookingWorld.At(11)), new DashboardStaffBooking(1, 11, BookingWorld.At(9, 30), BookingWorld.At(10))], []);

        var staff = DashboardService.StaffToday(data, day, "Europe/London", start, end);

        var sam = Assert.Single(staff);
        Assert.Equal((60, 120, 2), (sam.WorkingMinutes, sam.BookedMinutes, sam.AppointmentCount));
        Assert.Equal(100, sam.UtilisationPercent);
        Assert.Null(new DashboardSummary(day, data.Counters, [], [], [], []).UtilisationPercent);
    }

    [Fact]
    public async Task The_dashboard_page_shows_real_figures_and_confirms_a_pending_appointment()
    {
        var owner = await TestData.CreateOwnerAsync(Services, "Dashboard Page");
        using var client = new WebClient(sql.Web);
        await client.LoginAsync(owner.Email, TestData.Password);

        var empty = await client.GetHtmlAsync("/app");
        Assert.Contains("data-kb-stat=\"today\">0<", empty, StringComparison.Ordinal);
        Assert.Contains("data-kb-empty=\"today\"", empty, StringComparison.Ordinal);
        Assert.Contains("data-kb-empty=\"pending\"", empty, StringComparison.Ordinal);
        Assert.Contains("data-kb-empty=\"activity\"", empty, StringComparison.Ordinal);

        // A pending appointment in two days' time appears with a confirm button.
        long appointmentId;
        using (var scope = Services.CreateScope())
        {
            var actor = new Actor(owner.TenantId, owner.UserId);
            var locations = scope.ServiceProvider.GetRequiredService<ILocationRepository>();
            var location = await locations.CreateAsync(actor, new LocationInput("Main", "Europe/London", null, 0, null), Ct);
            await locations.ReplaceOpeningHoursAsync(actor, location, BookingWorld.EveryDay(0, 23), Ct);
            var staffRepository = scope.ServiceProvider.GetRequiredService<IStaffRepository>();
            var staff = await staffRepository.CreateAsync(actor, new StaffInput("Pat", null, null, "blue", true, 0, null), Ct);
            await staffRepository.ReplaceAvailabilityAsync(actor, staff, BookingWorld.EveryDay(0, 23), Ct);
            var services = scope.ServiceProvider.GetRequiredService<IServiceRepository>();
            var service = await services.CreateAsync(actor,
                new ServiceInput(null, "Consultation", null, 30, PricingMode.Fixed, 20m, 0, 0, 1, "blue", true, 0, [new ServiceRequirement(RequirementKind.Staff, null, 1)]), Ct);
            await services.ReplaceStaffAsync(actor, service, [staff], Ct);
            var customer = await scope.ServiceProvider.GetRequiredService<ICustomerRepository>()
                .CreateAsync(actor, new CustomerInput("Robin Pending", null, null, null, null, null, true, true, null), Ct);
            var local = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2).ToDateTime(new TimeOnly(10, 0));
            var engine = BookingWorld.Engine(scope);
            var booked = await engine.CreateAsync(new BookingRequest
            {
                TenantId = owner.TenantId,
                ActorUserId = owner.UserId,
                StartUtc = Booker.Domain.Booking.BookingClock.ToUtc(local, "Europe/London"),
                Services = [new BookingServiceLine(service)],
                Attendees = [new BookingAttendee(customer)],
                LocationId = location,
            }, Ct);
            await engine.ChangeStatusAsync(owner.TenantId, owner.UserId, booked.AppointmentId, booked.RowVersion, "Pending", cancellationToken: Ct);
            appointmentId = booked.AppointmentId;
        }

        var page = await client.GetHtmlAsync("/app");
        Assert.Contains("data-kb-stat=\"pending\">1<", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-stat=\"upcoming\">1<", page, StringComparison.Ordinal);
        Assert.Contains("Robin Pending", page, StringComparison.Ordinal);
        Assert.Contains("data-kb-dashboard-staff", page, StringComparison.Ordinal);

        using var confirmed = await client.PostFormAsync("/app", $"/app/dashboard/appointments/{appointmentId}/confirm",
            new Dictionary<string, string> { ["rowVersion"] = RowVersion(page) });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        var after = await client.GetHtmlAsync("/app");
        Assert.Contains("data-kb-stat=\"pending\">0<", after, StringComparison.Ordinal);
        Assert.Contains("data-kb-empty=\"pending\"", after, StringComparison.Ordinal);
        using (var scope = Services.CreateScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(owner.TenantId, appointmentId, Ct);
            Assert.Equal("Confirmed", stored!.Appointment.StatusCode);
        }

        // Another business's member cannot confirm it.
        var stranger = await TestData.CreateOwnerAsync(Services, "Dashboard Stranger");
        using var strangerClient = new WebClient(sql.Web);
        await strangerClient.LoginAsync(stranger.Email, TestData.Password);
        using var refused = await strangerClient.PostFormAsync("/app", $"/app/dashboard/appointments/{appointmentId}/confirm",
            new Dictionary<string, string> { ["rowVersion"] = RowVersion(page) });
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Contains("data-kb-empty=\"pending\"", await strangerClient.GetHtmlAsync("/app"), StringComparison.Ordinal);
    }

    private static string RowVersion(string html) =>
        System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "name=\"rowVersion\" value=\"(?<v>[^\"]+)\"").Groups["v"].Value);
}
