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
/// Phase 8 acceptance: customers book businesses of different industries online through the same services, and the
/// server works out the times and prices again when they confirm. Each business is set up from its industry's
/// template the way onboarding does; nothing in the test depends on which industry it is beyond the choices a
/// customer would make on the page.
/// </summary>
public sealed class PublicBookingTests(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => sql.Web.Services;

    /// <summary>A week ahead in the business's time zone, clear of every template's notice and within its advance limit.</summary>
    private static DateOnly Day
    {
        get
        {
            var london = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, BookingClock.Zone("Europe/London"));
            return DateOnly.FromDateTime(london).AddDays(8);
        }
    }

    private static DateTime At(int hour, int minute = 0, int dayOffset = 0) =>
        BookingClock.ToUtc(Day.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute)), "Europe/London");

    public static readonly TheoryData<string> Industries =
    [
        "Hairdressers", "Physiotherapists", "Counsellors", "PersonalTrainers", "YogaStudios", "DrivingInstructors",
        "Accountants", "Plumbers", "CarGarages", "EstateAgents", "Photographers", "BridalBoutiques", "MusicRehearsalRooms",
    ];

    [Theory]
    [MemberData(nameof(Industries))]
    public async Task Every_industry_is_booked_online_through_the_same_services(string industryCode)
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, industryCode, Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var found = await booking.FindBusinessAsync(business.Slug.ToUpperInvariant(), Ct);
        var catalogue = await booking.GetCatalogueAsync(found, Ct);
        Assert.NotEmpty(catalogue.Services);

        var service = catalogue.Services.First(s => !s.IsSession);
        var choice = new PublicChoice
        {
            Service = service.PublicId,
            Staff = service.NeedsStaff && !catalogue.Configuration.AllowAnyStaff ? catalogue.StaffFor(service)[0].PublicId : null,
        };

        // Times are found before the customer has given any details.
        var times = await booking.FindTimesAsync(catalogue, choice, Day, Day, Ct);
        Assert.NotEmpty(times);
        choice = choice with { StartUtc = times[0].StartUtc };

        var details = Details(catalogue, "casey-" + industryCode.ToLowerInvariant()) with { FieldValues = await RequiredFields.ForAsync(Services, found.TenantId, Ct) };
        if (catalogue.Configuration.CustomerPremises)
        {
            details = details with { Address = new PostalAddress("1 High Street", null, "London", null, "SW1A 1AA", "GB") };
        }

        var confirmation = await booking.BookAsync(catalogue, choice, details, cancellationToken: Ct);

        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(found.TenantId, confirmation.AppointmentId, Ct))!;
        Assert.Equal(BookingSource.Public, stored.Appointment.Source);
        Assert.Null(stored.Appointment.CreatedByUserId);
        Assert.Equal(times[0].StartUtc, stored.Appointment.StartUtc);
        Assert.Equal(catalogue.Resolved.BookingRules.PublicInitialStatus.ToString(), stored.Appointment.StatusCode);
        Assert.Equal(confirmation.Quote.Price, stored.Appointment.PriceAmount);
        Assert.Equal(service.Name, Assert.Single(stored.Services).Name);
        Assert.Equal(confirmation.CustomerId, Assert.Single(stored.Attendees).CustomerId);

        var view = (await booking.GetBookingAsync(found, confirmation.AppointmentId, confirmation.CustomerId, Ct))!;
        Assert.Equal(confirmation.BookingReference, view.BookingReference);
        Assert.True(view.CanCancel);
    }

    [Fact]
    public async Task A_salon_customer_books_the_stylist_they_choose_and_the_time_is_then_taken()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "Hairdressers", Ct, extraStaff: "Robin");
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await CatalogueAsync(booking, business);
        var service = catalogue.Services.Single(s => s.Name == "CutAndFinish");
        var robin = catalogue.StaffFor(service).Single(s => s.Name == "Robin");

        var choice = new PublicChoice { Service = service.PublicId, Staff = robin.PublicId, StartUtc = At(10) };
        var quote = await booking.QuoteAsync(catalogue, choice, Ct);
        Assert.Equal(["Robin"], quote.StaffNames);
        Assert.Equal(At(10, 45), quote.EndUtc);
        Assert.Equal(50m, quote.Price);

        var first = await booking.BookAsync(catalogue, choice, Details(catalogue, "alex"), cancellationToken: Ct);
        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(business.TenantId, first.AppointmentId, Ct))!;
        Assert.Equal("Robin", Assert.Single(stored.Staff).OwnerName);

        // Robin is no longer free at ten; the other stylist still is.
        var times = await booking.FindTimesAsync(catalogue, choice with { StartUtc = null }, Day, Day, Ct);
        Assert.DoesNotContain(times, t => t.StartUtc == At(10));
        var taken = await Assert.ThrowsAsync<DomainValidationException>(() => booking.BookAsync(catalogue, choice, Details(catalogue, "blake"), cancellationToken: Ct));
        Assert.Equal("PublicBooking.TimeTaken", taken.ReasonCode);
        var anyone = await booking.BookAsync(catalogue, choice with { Staff = null }, Details(catalogue, "blake"), cancellationToken: Ct);
        Assert.Equal(["Sam"], anyone.Quote.StaffNames);

        // The same email (in any case) is the same customer; their stored details are not changed by a visitor.
        var again = await booking.BookAsync(catalogue, choice with { StartUtc = At(14) }, Details(catalogue, "alex") with { Email = "ALEX@example.test", Name = "Someone else" }, cancellationToken: Ct);
        Assert.Equal(first.CustomerId, again.CustomerId);
        var customer = (await scope.ServiceProvider.GetRequiredService<ICustomerRepository>().GetAsync(business.TenantId, first.CustomerId, false, Ct))!;
        Assert.Equal("alex", customer.Customer.DisplayName);
    }

    [Fact]
    public async Task Choices_that_the_business_does_not_offer_are_refused()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "Counsellors", Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await CatalogueAsync(booking, business);
        var service = catalogue.Services[0];

        // Counsellors are always chosen by the client (allowAnyStaff is off in the template).
        var noStaff = await Assert.ThrowsAsync<DomainValidationException>(() => booking.FindTimesAsync(catalogue, new PublicChoice { Service = service.PublicId }, Day, Day, Ct));
        Assert.Equal("PublicBooking.ChooseStaff", noStaff.ReasonCode);
        var unknown = await Assert.ThrowsAsync<DomainValidationException>(() => booking.QuoteAsync(catalogue, new PublicChoice { Service = Guid.NewGuid(), StartUtc = At(10) }, Ct));
        Assert.Equal("PublicBooking.ChooseService", unknown.ReasonCode);
        var stranger = await Assert.ThrowsAsync<DomainValidationException>(() => booking.QuoteAsync(catalogue,
            new PublicChoice { Service = service.PublicId, Staff = Guid.NewGuid(), StartUtc = At(10) }, Ct));
        Assert.Equal("Booking.StaffNotQualified", stranger.ReasonCode);
        var places = await Assert.ThrowsAsync<DomainValidationException>(() => booking.QuoteAsync(catalogue,
            new PublicChoice { Service = service.PublicId, Staff = catalogue.Staff[0].PublicId, StartUtc = At(10), Places = 3 }, Ct));
        Assert.Equal("Booking.PlacesInvalid", places.ReasonCode);

        // A time inside the notice period, or one not on the grid of times offered, cannot be booked.
        var staffChoice = new PublicChoice { Service = service.PublicId, Staff = catalogue.Staff[0].PublicId };
        foreach (var start in new[] { DateTime.UtcNow.AddHours(2), At(10, 7) })
        {
            var refused = await Assert.ThrowsAsync<DomainValidationException>(() => booking.BookAsync(catalogue, staffChoice with { StartUtc = start }, Details(catalogue, "drew"), cancellationToken: Ct));
            Assert.Equal("PublicBooking.TimeTaken", refused.ReasonCode);
        }

        // A service that is not bookable online is not offered at all.
        using (var setup = Services.CreateScope())
        {
            var repository = setup.ServiceProvider.GetRequiredService<IServiceRepository>();
            await repository.CreateAsync(new Actor(business.TenantId, business.OwnerUserId), new ServiceInput(null, "Hidden", null, 30, PricingMode.Fixed, 10m, 0, 0, 1, "blue", false, 9,
                [new ServiceRequirement(RequirementKind.Staff, null, 1)]), Ct);
        }

        Assert.DoesNotContain((await CatalogueAsync(booking, business)).Services, s => s.Name == "Hidden");
    }

    [Fact]
    public async Task A_studio_price_per_hour_is_recalculated_for_the_hours_chosen()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "Photographers", Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await CatalogueAsync(booking, business);
        var hire = catalogue.Services.Single(s => s.Name == "StudioHire");
        Assert.Equal(PricingMode.PerHour, hire.PricingMode);
        var studio = Assert.Single(catalogue.ResourcesFor(hire), r => r.Name.StartsWith("Studio", StringComparison.Ordinal));

        var choice = new PublicChoice { Service = hire.PublicId, Resource = studio.PublicId, Duration = 210, StartUtc = At(9) };
        var times = await booking.FindTimesAsync(catalogue, choice with { StartUtc = null }, Day, Day, Ct);
        Assert.Contains(times, t => t.StartUtc == At(9) && t.EndUtc == At(12, 30));

        var confirmation = await booking.BookAsync(catalogue, choice, Details(catalogue, "kit"), cancellationToken: Ct);
        // Three and a half hours at 50 an hour, rounded up to whole hours by the template.
        Assert.Equal(200m, confirmation.Quote.Price);
        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(business.TenantId, confirmation.AppointmentId, Ct))!;
        Assert.Equal(200m, stored.Appointment.PriceAmount);
        Assert.Equal(At(12, 30), stored.Appointment.EndUtc);
        Assert.Equal(studio.ResourceId, Assert.Single(stored.Resources).OwnerId);

        // The studio is now busy (with its clean-up time) for anyone else.
        var after = await booking.FindTimesAsync(catalogue, choice with { StartUtc = null, Duration = 60 }, Day, Day, Ct);
        Assert.DoesNotContain(after, t => t.StartUtc < At(13) && t.EndUtc > At(9));
    }

    [Fact]
    public async Task A_customer_joins_a_scheduled_class_and_takes_the_places_they_ask_for()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "YogaStudios", Ct);
        long sessionId;
        using (var setup = Services.CreateScope())
        {
            var classService = business.ServiceIds["BeginnersClass"];
            sessionId = (await BookingWorld.Engine(setup).CreateAsync(new BookingRequest
            {
                TenantId = business.TenantId,
                ActorUserId = business.OwnerUserId,
                StartUtc = At(18),
                Services = [new BookingServiceLine(classService)],
                Attendees = [],
            }, Ct)).AppointmentId;
        }

        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await CatalogueAsync(booking, business);
        var beginners = catalogue.Services.Single(s => s.Name == "BeginnersClass");
        Assert.True(beginners.IsSession);
        var session = Assert.Single(await booking.ListSessionsAsync(catalogue, new PublicChoice { Service = beginners.PublicId }, At(0), At(0, dayOffset: 1), Ct));
        Assert.Equal(12, session.PlacesLeft);
        Assert.Equal("Sam", session.StaffName);
        Assert.Equal("PublicBooking.ChooseSession", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            booking.FindTimesAsync(catalogue, new PublicChoice { Service = beginners.PublicId }, Day, Day, Ct))).ReasonCode);

        var choice = new PublicChoice { Service = beginners.PublicId, Session = session.PublicId, Places = 3 };
        var confirmation = await booking.BookAsync(catalogue, choice, Details(catalogue, "jo"), cancellationToken: Ct);
        Assert.Equal(sessionId, confirmation.AppointmentId);
        Assert.Equal(150m, confirmation.Quote.Price);

        var left = Assert.Single(await booking.ListSessionsAsync(catalogue, choice, At(0), At(0, dayOffset: 1), Ct));
        Assert.Equal(9, left.PlacesLeft);
        Assert.Equal("Booking.TooManyPlaces", (await Assert.ThrowsAsync<DomainValidationException>(() =>
            booking.QuoteAsync(catalogue, choice with { Places = 10 }, Ct))).ReasonCode);
        Assert.Empty(await booking.ListSessionsAsync(catalogue, choice with { Places = 10 }, At(0), At(0, dayOffset: 1), Ct));

        // Cancelling gives the places back and leaves the class running.
        var view = (await booking.GetBookingAsync(catalogue.Business, sessionId, confirmation.CustomerId, Ct))!;
        Assert.Equal(3, view.Places);
        await booking.CancelAsync(catalogue.Business, sessionId, confirmation.CustomerId, Ct);
        Assert.True((await booking.GetBookingAsync(catalogue.Business, sessionId, confirmation.CustomerId, Ct))!.IsCancelled);
        Assert.Equal(12, Assert.Single(await booking.ListSessionsAsync(catalogue, choice, At(0), At(0, dayOffset: 1), Ct)).PlacesLeft);
    }

    [Fact]
    public async Task A_mobile_business_needs_an_address_inside_its_service_area()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "Plumbers", Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await CatalogueAsync(booking, business);
        var callout = catalogue.Services.Single(s => s.Name == "Callout");
        var choice = new PublicChoice { Service = callout.PublicId, StartUtc = At(11) };

        // Times are offered before the address is known; the address is checked on confirmation.
        Assert.Contains(await booking.FindTimesAsync(catalogue, choice with { StartUtc = null }, Day, Day, Ct), t => t.StartUtc == At(11));
        var none = await Assert.ThrowsAsync<DomainValidationException>(() => booking.BookAsync(catalogue, choice, Details(catalogue, "lee"), cancellationToken: Ct));
        Assert.Equal("Booking.AddressRequired", none.ReasonCode);
        var outside = await Assert.ThrowsAnyAsync<BookerException>(() => booking.BookAsync(catalogue, choice,
            Details(catalogue, "lee") with { Address = new PostalAddress("1 Market Street", null, "Manchester", null, "M1 1AA", "GB") }, cancellationToken: Ct));
        Assert.StartsWith("Booking.", outside.ReasonCode, StringComparison.Ordinal);

        var job = catalogue.Fields.Single(f => f.FieldKey == "JobDescription");
        var details = Details(catalogue, "lee") with
        {
            Address = new PostalAddress("10 Downing Street", null, "London", null, "SW1A 2AA", "GB"),
            FieldValues = [new CustomFieldValue(job.CustomFieldDefinitionId, Text: "Dripping tap")],
        };
        var confirmation = await booking.BookAsync(catalogue, choice, details, cancellationToken: Ct);
        Assert.Equal("Pending", confirmation.StatusCode);
        var stored = (await scope.ServiceProvider.GetRequiredService<IAppointmentRepository>().GetAsync(business.TenantId, confirmation.AppointmentId, Ct))!;
        Assert.NotNull(stored.Appointment.AddressId);
    }

    [Fact]
    public async Task A_booking_that_needs_a_deposit_is_refused_until_online_payment_exists()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "Hairdressers", Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var catalogue = await CatalogueAsync(booking, business);
        var paid = catalogue with { Configuration = catalogue.Configuration with { DepositMode = "Percent", DepositValue = 20 } };
        var cut = paid.Services.Single(s => s.Name == "CutAndFinish");
        var choice = new PublicChoice { Service = cut.PublicId, StartUtc = At(10) };

        var quote = await booking.QuoteAsync(paid, choice, Ct);
        Assert.Equal(10m, quote.Deposit);
        var refused = await Assert.ThrowsAsync<DomainValidationException>(() => booking.BookAsync(paid, choice, Details(paid, "pat"), cancellationToken: Ct));
        Assert.Equal("PublicBooking.PaymentUnavailable", refused.ReasonCode);

        // A free service needs no deposit and can still be booked.
        var free = paid.Services.Single(s => s.Name == "Consultation");
        Assert.Equal(0m, (await booking.BookAsync(paid, new PublicChoice { Service = free.PublicId, StartUtc = At(10) }, Details(paid, "pat"), cancellationToken: Ct)).Quote.Deposit);
    }

    [Fact]
    public async Task Customers_cancel_online_only_within_the_cancellation_notice()
    {
        var business = await PublicBusinessSetup.CreateAsync(Services, "Hairdressers", Ct);
        PublicConfirmation early, late;
        PublicBusiness found;
        using (var scope = Services.CreateScope())
        {
            var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
            var catalogue = await CatalogueAsync(booking, business);
            found = catalogue.Business;
            var cut = catalogue.Services.Single(s => s.Name == "CutAndFinish");
            early = await booking.BookAsync(catalogue, new PublicChoice { Service = cut.PublicId, StartUtc = At(9) }, Details(catalogue, "max"), cancellationToken: Ct);
            late = await booking.BookAsync(catalogue, new PublicChoice { Service = cut.PublicId, StartUtc = At(12) }, Details(catalogue, "max"), cancellationToken: Ct);

            await booking.CancelAsync(found, early.AppointmentId, early.CustomerId, Ct);
            var cancelled = (await booking.GetBookingAsync(found, early.AppointmentId, early.CustomerId, Ct))!;
            Assert.True(cancelled.IsCancelled);
            Assert.False(cancelled.CanCancel);
            Assert.Equal(AppointmentStatusCatalogue.Cancelled, cancelled.StatusCode);
        }

        // Two hours before the appointment, inside the salon's 24-hour notice.
        using (var scope = Services.CreateScope())
        {
            var clock = new ShiftedClock(At(10) - DateTime.UtcNow);
            var engine = BookingWorld.Engine(scope, clock: clock);
            var booking = ActivatorUtilities.CreateInstance<PublicBookingService>(scope.ServiceProvider, engine, (TimeProvider)clock);
            var view = (await booking.GetBookingAsync(found, late.AppointmentId, late.CustomerId, Ct))!;
            Assert.False(view.CanCancel);
            Assert.Equal(At(12).AddHours(-24), view.CancelByUtc);
            var refused = await Assert.ThrowsAsync<DomainValidationException>(() => booking.CancelAsync(found, late.AppointmentId, late.CustomerId, Ct));
            Assert.Equal("Booking.CancellationTooLate", refused.ReasonCode);
        }
    }

    [Fact]
    public async Task One_business_cannot_reach_another_businesses_services_or_bookings()
    {
        var first = await PublicBusinessSetup.CreateAsync(Services, "Hairdressers", Ct);
        var second = await PublicBusinessSetup.CreateAsync(Services, "Hairdressers", Ct);
        using var scope = Services.CreateScope();
        var booking = scope.ServiceProvider.GetRequiredService<PublicBookingService>();
        var mine = await CatalogueAsync(booking, first);
        var theirs = await CatalogueAsync(booking, second);
        Assert.NotEqual(mine.Business.TenantId, theirs.Business.TenantId);

        var cut = mine.Services.Single(s => s.Name == "CutAndFinish");
        var booked = await booking.BookAsync(mine, new PublicChoice { Service = cut.PublicId, StartUtc = At(9) }, Details(mine, "ray"), cancellationToken: Ct);

        // The first business's service id means nothing on the second business's page.
        var refused = await Assert.ThrowsAsync<DomainValidationException>(() => booking.QuoteAsync(theirs, new PublicChoice { Service = cut.PublicId, StartUtc = At(9) }, Ct));
        Assert.Equal("PublicBooking.ChooseService", refused.ReasonCode);
        Assert.Null(await booking.GetBookingAsync(theirs.Business, booked.AppointmentId, booked.CustomerId, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => booking.CancelAsync(theirs.Business, booked.AppointmentId, booked.CustomerId, Ct));
        Assert.Null(await booking.GetBookingAsync(mine.Business, booked.AppointmentId, booked.CustomerId + 1, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => booking.FindBusinessAsync("no-such-business-" + Guid.NewGuid().ToString("N")[..8], Ct));
    }

    private static async Task<PublicCatalogue> CatalogueAsync(PublicBookingService booking, PublicBusinessSetup business) =>
        await booking.GetCatalogueAsync(await booking.FindBusinessAsync(business.Slug, Ct), Ct);

    private static PublicDetails Details(PublicCatalogue catalogue, string name) =>
        new(name, name + "@example.test", null, catalogue.Business.DefaultCulture, null, []);
}
