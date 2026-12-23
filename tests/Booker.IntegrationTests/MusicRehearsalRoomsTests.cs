using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.PublicBooking;
using Booker.Application.Templates;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Domain.Management;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>
/// Phase 14, the core architectural test (spec Phase 14, TEMPLATE_SCHEMA §9): Private Music Rehearsal Rooms, an
/// industry that was not in the original catalogue, added with a template file and seed rows only. Each test is one
/// requirement of the spec, met by the existing generic engine with the business's own resolved configuration: no
/// fixed configuration, no test double for the engine and nothing in the engine that knows about music.
/// </summary>
public sealed class MusicRehearsalRoomsTests(SqlServerFixture sql)
{
    private const string Industry = "MusicRehearsalRooms";
    private const string Template = "studio.music-rehearsal";

    private static readonly string[] TemplateTerms = ["Term.Resource", "Term.Appointment", "Term.Customer", "Term.Staff"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    /// <summary>A week ahead in London, clear of the template's notice and within its advance limit.</summary>
    private static DateOnly Day => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, BookingClock.Zone("Europe/London"))).AddDays(8);

    private static DateTime At(int hour, int minute = 0, int dayOffset = 0) =>
        BookingClock.ToUtc(Day.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute)), "Europe/London");

    // ------------------------------------------------------------------ Industry definition and template

    [Fact]
    public async Task The_new_industry_is_selectable_and_resolves_to_its_own_template_and_terminology()
    {
        var studio = await RehearsalStudio.CreateAsync(Services, Ct);
        using var scope = Services.CreateScope();

        var industry = (await scope.ServiceProvider.GetRequiredService<IReferenceDataRepository>().ListIndustriesAsync(Ct)).Single(i => i.Code == Industry);
        Assert.True(industry.IsAvailable);
        Assert.Equal("StudioCreative", industry.CategoryCode);
        Assert.Equal(Template, industry.TemplateCode);
        var published = await scope.ServiceProvider.GetRequiredService<ITemplateRepository>().FindAsync(Template, cancellationToken: Ct);
        Assert.Equal(TemplateVersionStatus.Published, published!.Status);

        Assert.Equal(Template, studio.Resolved.Template.TemplateCode);
        var configuration = studio.Configuration;
        Assert.Equal(AllocationMode.Required, configuration.ResourceMode);
        Assert.Equal(AllocationMode.Optional, configuration.StaffMode);
        Assert.True(configuration.VariableDuration);
        Assert.Equal((60, 480, 30), (configuration.MinDurationMinutes, configuration.MaxDurationMinutes, configuration.DurationStepMinutes));
        Assert.True(configuration.CustomerSelectsDuration);
        Assert.Equal(60, configuration.PricingUnitMinutes);
        Assert.True(configuration.UsesBuffers);
        Assert.True(configuration.Recurrence);
        Assert.Equal(["Fortnightly", "Weekly"], configuration.RecurrenceFrequencies.Order());

        // English and French terminology comes from the template.
        var terms = scope.ServiceProvider.GetRequiredService<TerminologyService>();
        Assert.Equal(new TermForms("Room", "Rooms"), terms.Resolve(studio.Resolved, "Term.Resource", "en-GB").Forms);
        Assert.Equal(new TermForms("Salle", "Salles"), terms.Resolve(studio.Resolved, "Term.Resource", "fr-FR").Forms);
        Assert.Equal(new TermForms("Session", "Sessions"), terms.Resolve(studio.Resolved, "Term.Appointment", "en-GB").Forms);
        Assert.Equal(new TermForms("Séance", "Séances"), terms.Resolve(studio.Resolved, "Term.Appointment", "fr-FR").Forms);
        Assert.Equal(new TermForms("Salle de répétition", "Salles de répétition"), terms.Resolve(studio.Resolved, "Term.ResourceType.RehearsalRoom", "fr-FR").Forms);
        Assert.All(TemplateTerms,
            key => Assert.Equal(TerminologySource.Template, terms.Resolve(studio.Resolved, key, "fr-FR").Source));

        // The custom fields came from the template, the musician count marked as the attendee count.
        var fields = await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListAsync(studio.TenantId, FieldEntity.Appointment, Ct);
        Assert.Equal(["BacklineRequired", "BandName", "Musicians"], fields.Select(f => f.FieldKey).Order());
        var musicians = fields.Single(f => f.FieldKey == "Musicians");
        Assert.True(musicians.CountsAsAttendees);
        Assert.True(musicians.IsRequired);
        Assert.Equal("Nombre de musiciens", musicians.Label("fr-FR", "en-GB"));
    }

    // ------------------------------------------------------------------ Capacities, prices and durations

    [Fact]
    public async Task Rooms_have_their_own_capacity_and_hourly_rate_and_sessions_last_as_long_as_chosen()
    {
        var studio = await RehearsalStudio.CreateAsync(Services, Ct);
        using var scope = Services.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<AppointmentBookingService>();
        var band = await studio.World.CustomerAsync("The Larks", Ct);

        // Two and a half hours in the small room at 15 an hour, rounded up to three hours by the template.
        var small = await engine.CreateAsync(studio.Hire(At(10), studio.SmallRoom, band, minutes: 150, musicians: 3), Ct);
        Assert.Equal(At(12, 30), small.Plan.EndUtc);
        Assert.Equal(45m, small.Plan.PriceAmount);
        Assert.Equal(studio.SmallRoom, Assert.Single(small.Plan.Resources).OwnerId);
        Assert.Empty(small.Plan.Staff);

        // One hour in the large room at its own rate; four hours in the medium room at its own rate.
        var large = await engine.CreateAsync(studio.Hire(At(10), studio.LargeRoom, band, minutes: 60, musicians: 9), Ct);
        Assert.Equal(40m, large.Plan.PriceAmount);
        var medium = await engine.CreateAsync(studio.Hire(At(10), studio.MediumRoom, band, minutes: 240, musicians: 6), Ct);
        Assert.Equal(100m, medium.Plan.PriceAmount);

        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(studio.TenantId, small.AppointmentId, Ct))!;
        Assert.Equal(45m, stored.Appointment.PriceAmount);
        Assert.Equal(At(12, 30), stored.Appointment.EndUtc);

        // A room never takes more musicians than it holds; the count is required and must be whole.
        // A named room that is too small is unavailable to that band.
        Assert.Equal("Booking.ResourceUnavailable", await RefusedAsync(() => engine.CreateAsync(studio.Hire(At(15), studio.SmallRoom, band, musicians: 5), Ct)));
        Assert.Equal("Booking.ResourceUnavailable", await RefusedAsync(() => engine.CreateAsync(studio.Hire(At(15), studio.MediumRoom, band, musicians: 7), Ct)));
        Assert.Equal("Booking.NoResourceAvailable", await RefusedAsync(() => engine.CreateAsync(studio.Hire(At(15), null, band, musicians: 11), Ct)));
        Assert.Equal("Booking.FieldRequired", await RefusedAsync(() => engine.CreateAsync(studio.Hire(At(15), studio.SmallRoom, band, musicians: null), Ct)));
        Assert.Equal("Booking.FieldInvalid", await RefusedAsync(() => engine.CreateAsync(studio.Hire(At(15), studio.SmallRoom, band, musicians: 2.5m), Ct)));

        // Any room that fits the band is chosen when none is named.
        var anyRoom = await engine.CreateAsync(studio.Hire(At(15), null, band, musicians: 8), Ct);
        Assert.Equal(studio.LargeRoom, Assert.Single(anyRoom.Plan.Resources).OwnerId);

        // Durations follow the template: one to eight hours in half-hour steps.
        foreach (var minutes in new[] { 30, 90 + 15, 510 })
        {
            await Assert.ThrowsAsync<DomainValidationException>(() => engine.CreateAsync(studio.Hire(At(15, dayOffset: 1), studio.SmallRoom, band, minutes: minutes), Ct));
        }

        var longest = await engine.CreateAsync(studio.Hire(At(9, dayOffset: 1), studio.SmallRoom, band, minutes: 480), Ct);
        Assert.Equal(At(17, dayOffset: 1), longest.Plan.EndUtc);
        Assert.Equal(120m, longest.Plan.PriceAmount);
    }

    // ------------------------------------------------------------------ Conflicts and buffers

    [Fact]
    public async Task A_room_is_never_double_booked_and_stays_blocked_for_its_cleanup_time()
    {
        var studio = await RehearsalStudio.CreateAsync(Services, Ct);
        using var scope = Services.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<AppointmentBookingService>();
        var larks = await studio.World.CustomerAsync("The Larks", Ct);
        var owls = await studio.World.CustomerAsync("The Owls", Ct);

        var first = await engine.CreateAsync(studio.Hire(At(10), studio.MediumRoom, larks), Ct);
        var block = Assert.Single(first.Plan.Resources).Block;
        Assert.Equal((At(10), At(12, 15)), (block.Start, block.End));

        // Overlapping the session, or its fifteen minutes of cleanup, is refused; straight after it is not.
        foreach (var start in new[] { At(11), At(12), At(8, 30) })
        {
            Assert.Equal("Booking.ResourceUnavailable", await RefusedAsync(() => engine.CreateAsync(studio.Hire(start, studio.MediumRoom, owls), Ct)));
        }

        var after = await engine.CreateAsync(studio.Hire(At(12, 15), studio.MediumRoom, owls), Ct);
        Assert.Equal(At(14, 15), after.Plan.EndUtc);

        // The other rooms are unaffected, and the free times shown for the medium room leave the cleanup alone.
        await engine.CreateAsync(studio.Hire(At(11), studio.SmallRoom, owls), Ct);
        var slots = await scope.ServiceProvider.GetRequiredService<AvailabilityService>()
            .FindSlotsAsync(studio.Hire(At(8), studio.MediumRoom, owls, minutes: 60), Day, Day, Ct);
        Assert.NotEmpty(slots);
        Assert.DoesNotContain(slots, s => s.StartUtc < At(14, 30) && s.EndUtc > At(10));

        // Two bands racing for the same room at the same time: exactly one gets it.
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            using var race = Services.CreateScope();
            var customer = i % 2 == 0 ? larks : owls;
            try
            {
                await race.ServiceProvider.GetRequiredService<AppointmentBookingService>()
                    .CreateAsync(studio.Hire(At(17), studio.LargeRoom, customer), Ct);
                return "Booked";
            }
            catch (BookingConflictException)
            {
                // Lost at the authoritative SQL check.
                return "Conflict";
            }
            catch (DomainValidationException e) when (e.ReasonCode == "Booking.ResourceUnavailable")
            {
                // Lost before it got there: the room was already shown as taken.
                return "Conflict";
            }
        }));
        Assert.Equal(1, outcomes.Count(o => o == "Booked"));
        Assert.Equal(5, outcomes.Count(o => o == "Conflict"));
    }

    // ------------------------------------------------------------------ Optional staff

    [Fact]
    public async Task Staff_are_optional_and_an_engineer_is_held_only_when_the_booking_type_needs_one()
    {
        var studio = await RehearsalStudio.CreateAsync(Services, Ct);
        using var scope = Services.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<AppointmentBookingService>();
        var band = await studio.World.CustomerAsync("The Wrens", Ct);

        var plain = await engine.CreateAsync(studio.Hire(At(10), studio.SmallRoom, band), Ct);
        Assert.Empty(plain.Plan.Staff);

        var engineered = await engine.CreateAsync(studio.Hire(At(10), studio.MediumRoom, band, service: studio.RoomWithEngineer, minutes: 180), Ct);
        Assert.Equal([studio.Engineer], engineered.Plan.Staff.Select(s => s.OwnerId));

        // There is one engineer: asking for the engineer at a busy time is refused, even in a free room.
        Assert.Equal("Booking.StaffUnavailable", await RefusedAsync(() =>
            engine.CreateAsync(studio.Hire(At(11), studio.LargeRoom, band, service: studio.RoomWithEngineer, minutes: 120) with { StaffIds = [studio.Engineer] }, Ct)));

        // Staff allocation is optional for this industry (StaffAllocation.mode = Optional): without a named engineer
        // the room is still booked, with nobody held. The engineer's time is never double booked.
        var unstaffed = await engine.CreateAsync(studio.Hire(At(11), studio.LargeRoom, band, service: studio.RoomWithEngineer, minutes: 120), Ct);
        Assert.Empty(unstaffed.Plan.Staff);
        var later = await engine.CreateAsync(studio.Hire(At(14), studio.LargeRoom, band, service: studio.RoomWithEngineer, minutes: 120), Ct);
        Assert.Equal([studio.Engineer], later.Plan.Staff.Select(s => s.OwnerId));
    }

    // ------------------------------------------------------------------ Recurrence

    [Fact]
    public async Task A_band_books_a_weekly_or_fortnightly_rehearsal_and_dates_the_room_is_taken_are_reported()
    {
        var studio = await RehearsalStudio.CreateAsync(Services, Ct);
        using var scope = Services.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<AppointmentBookingService>();
        var recurrence = scope.ServiceProvider.GetRequiredService<RecurrenceService>();
        var larks = await studio.World.CustomerAsync("The Larks", Ct);
        var owls = await studio.World.CustomerAsync("The Owls", Ct);

        // Another band already has the medium room in the third week.
        await engine.CreateAsync(studio.Hire(At(14, dayOffset: 14), studio.MediumRoom, owls), Ct);

        var weekly = await recurrence.CreateSeriesAsync(studio.Hire(At(14), studio.MediumRoom, larks, musicians: 5), new RecurrenceRequest(RecurrenceFrequency.Weekly, Count: 4), Ct);
        Assert.Equal([Day, Day.AddDays(7), Day.AddDays(21)], weekly.Created.Select(o => o.OccurrenceDate));
        Assert.Equal(Day.AddDays(14), Assert.Single(weekly.Conflicts).Date);

        var appointments = scope.ServiceProvider.GetRequiredService<IAppointmentRepository>();
        foreach (var occurrence in weekly.Created)
        {
            var stored = (await appointments.GetAsync(studio.TenantId, occurrence.AppointmentId, Ct))!;
            Assert.Equal(studio.MediumRoom, Assert.Single(stored.Resources).OwnerId);
            Assert.Equal(weekly.RecurrenceRuleId, stored.Appointment.RecurrenceRuleId);
            Assert.Equal(50m, stored.Appointment.PriceAmount);
        }

        var fortnightly = await recurrence.CreateSeriesAsync(studio.Hire(At(18), studio.LargeRoom, owls), new RecurrenceRequest(RecurrenceFrequency.Fortnightly, Count: 3), Ct);
        Assert.Equal([Day, Day.AddDays(14), Day.AddDays(28)], fortnightly.Created.Select(o => o.OccurrenceDate));
        Assert.Empty(fortnightly.Conflicts);

        // Only the frequencies the template allows.
        Assert.Equal("Recurrence.FrequencyNotAllowed", await RefusedAsync(() =>
            recurrence.CreateSeriesAsync(studio.Hire(At(9), studio.SmallRoom, larks), new RecurrenceRequest(RecurrenceFrequency.Daily, Count: 3), Ct)));
    }

    // ------------------------------------------------------------------ Online booking

    [Fact]
    public async Task Musicians_book_a_room_online_for_the_hours_they_choose_and_the_room_is_then_taken()
    {
        var studio = await RehearsalStudio.CreateAsync(Services, Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await booking.GetCatalogueAsync(await booking.FindBusinessAsync(studio.Slug, Ct), Ct);
        Assert.Equal(["Service", "Resource", "Duration", "DateTime", "Details", "Review"], catalogue.Resolved.Template.PublicBookingSteps.Select(s => s.ToString()));

        var hire = catalogue.Services.Single(s => s.ServiceId == studio.RoomHire);
        Assert.Equal(PricingMode.PerHour, hire.PricingMode);
        Assert.Equal(["Large", "Medium", "Small"], catalogue.ResourcesFor(hire).Select(r => r.Name).Order());
        var large = catalogue.ResourcesFor(hire).Single(r => r.ResourceId == studio.LargeRoom);
        Assert.Equal(10, large.Capacity);

        var choice = new PublicChoice { Service = hire.PublicId, Resource = large.PublicId, Duration = 150 };
        var times = await booking.FindTimesAsync(catalogue, choice, Day, Day, Ct);
        Assert.Contains(times, t => t.StartUtc == At(10) && t.EndUtc == At(12, 30));
        choice = choice with { StartUtc = At(10) };

        var quote = await booking.QuoteAsync(catalogue, choice, Ct);
        Assert.Equal(120m, quote.Price);

        var confirmation = await booking.BookAsync(catalogue, choice, studio.Details(catalogue, "jo", musicians: 7, band: "Jo and the Jets"), cancellationToken: Ct);
        Assert.Equal("Confirmed", confirmation.StatusCode);
        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(studio.TenantId, confirmation.AppointmentId, Ct))!;
        Assert.Equal(BookingSource.Public, stored.Appointment.Source);
        Assert.Equal(120m, stored.Appointment.PriceAmount);
        Assert.Equal(studio.LargeRoom, Assert.Single(stored.Resources).OwnerId);
        var values = await scope.ServiceProvider.GetRequiredService<ICustomFieldRepository>().ListValuesAsync(studio.TenantId, FieldEntity.Appointment, confirmation.AppointmentId, Ct);
        Assert.Equal(7m, values.Single(v => v.CustomFieldDefinitionId == studio.Field("Musicians")).Number);
        Assert.Equal("Jo and the Jets", values.Single(v => v.CustomFieldDefinitionId == studio.Field("BandName")).Text);

        // The room, with its cleanup, is gone for everyone else; too many musicians for a room is refused online too.
        var after = await booking.FindTimesAsync(catalogue, choice with { StartUtc = null, Duration = 60 }, Day, Day, Ct);
        Assert.DoesNotContain(after, t => t.StartUtc < At(12, 45) && t.EndUtc > At(10));
        var taken = await Assert.ThrowsAsync<DomainValidationException>(() =>
            booking.BookAsync(catalogue, choice, studio.Details(catalogue, "kim", musicians: 4), cancellationToken: Ct));
        Assert.Equal("PublicBooking.TimeTaken", taken.ReasonCode);

        var small = catalogue.ResourcesFor(hire).Single(r => r.ResourceId == studio.SmallRoom);
        Assert.Equal("Booking.ResourceUnavailable", await RefusedAsync(() =>
            booking.BookAsync(catalogue, choice with { Resource = small.PublicId, StartUtc = At(14) }, studio.Details(catalogue, "kim", musicians: 6), cancellationToken: Ct)));
    }

    private static async Task<string> RefusedAsync(Func<Task> action) =>
        (await Assert.ThrowsAsync<DomainValidationException>(action)).ReasonCode;
}
