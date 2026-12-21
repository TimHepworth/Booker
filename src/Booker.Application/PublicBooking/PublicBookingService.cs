using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Entitlements;
using Booker.Application.Management;
using Booker.Application.Payments;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;

namespace Booker.Application.PublicBooking;

/// <summary>
/// Online booking by customers (spec §18): what a business offers, the times that fit, and the booking itself.
/// Every choice arrives as a public id and is checked again here; times and prices are always recalculated by the
/// engine when the customer confirms. Generic: the steps and choices come from the business's configuration.
/// </summary>
public sealed class PublicBookingService(
    IPublicBookingRepository repository,
    IBookingConfigurationProvider configurations,
    ConfigurationResolver resolver,
    IServiceRepository services,
    IStaffRepository staff,
    IResourceRepository resources,
    ICustomFieldRepository customFields,
    AvailabilityService availability,
    AppointmentBookingService engine,
    IAppointmentRepository appointments,
    ISubscriptionEntitlementService entitlements,
    CustomerPaymentService payments,
    TimeProvider clock)
{
    /// <summary>How far ahead a search for times looks at once.</summary>
    public const int SearchDays = 14;

    public async Task<PublicBusiness> FindBusinessAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 80)
        {
            throw new NotFoundException();
        }

        var business = await repository.FindBusinessAsync(slug.Trim().ToLowerInvariant(), cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        // Every plan includes online booking today, but it is a plan feature like any other (spec §22).
        if (!await entitlements.IsEnabledAsync(business.TenantId, FeatureKeys.PublicOnlineBooking, cancellationToken).ConfigureAwait(false))
        {
            throw new NotFoundException();
        }

        return business;
    }

    public async Task<PublicCatalogue> GetCatalogueAsync(PublicBusiness business, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(business);
        var tenantId = business.TenantId;
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var resolved = await resolver.ResolveAsync(tenantId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();

        var offered = new List<PublicService>();
        foreach (var service in (await services.ListAsync(tenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
                     .Where(s => s.IsActive && s.IsOnlineBookable).OrderBy(s => s.SortOrder).ThenBy(s => s.Name, StringComparer.CurrentCulture))
        {
            var details = await services.GetAsync(tenantId, service.ServiceId, cancellationToken).ConfigureAwait(false);
            if (details is null)
            {
                continue;
            }

            var needsStaff = configuration.StaffMode != AllocationMode.None && details.Requirements.Any(r => r.Kind == RequirementKind.Staff);
            var resourceTypes = configuration.ResourceMode == AllocationMode.None
                ? []
                : details.Requirements.Where(r => r.Kind == RequirementKind.Resource && r.ResourceTypeId is not null).Select(r => r.ResourceTypeId!.Value).Distinct().ToList();
            offered.Add(new PublicService(
                service.ServiceId, service.PublicId, service.Name, service.Description, service.CategoryName, service.DurationMinutes, service.PricingMode,
                service.PricingMode == PricingMode.Free ? null : service.PriceAmount, service.CurrencyCode, service.Capacity,
                configuration.GroupSessions && service.Capacity > 1, needsStaff, details.StaffIds, resourceTypes));
        }

        var people = (await staff.ListAsync(tenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
            .Where(s => s.IsActive && s.IsBookable).OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName, StringComparer.CurrentCulture)
            .Select(s => new PublicStaff(s.StaffId, s.PublicId, s.DisplayName)).ToList();
        var things = configuration.ResourceMode == AllocationMode.None
            ? []
            : (await resources.ListAsync(tenantId, cancellationToken: cancellationToken).ConfigureAwait(false))
                .Where(r => r.IsActive && r.IsBookable).OrderBy(r => r.SortOrder).ThenBy(r => r.Name, StringComparer.CurrentCulture)
                .Select(r => new PublicResource(r.ResourceId, r.PublicId, r.ResourceTypeId, r.Name, r.Capacity)).ToList();
        var fields = (await customFields.ListAsync(tenantId, FieldEntity.Appointment, cancellationToken).ConfigureAwait(false))
            .Where(f => f.IsActive && f.ShowInPublicBooking).OrderBy(f => f.SortOrder).ToList();

        return new PublicCatalogue(business, configuration, resolved, offered, people, things, fields);
    }

    /// <summary>Times the choice fits between two local dates (at most <see cref="AvailabilityService.MaxDays"/>).</summary>
    public Task<IReadOnlyList<AvailableSlot>> FindTimesAsync(
        PublicCatalogue catalogue, PublicChoice choice, DateOnly fromLocalDate, DateOnly toLocalDate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(choice);
        var service = ServiceFor(catalogue, choice);
        if (service.IsSession)
        {
            throw new DomainValidationException("PublicBooking.ChooseSession");
        }

        return availability.FindSlotsAsync(Request(catalogue, service, choice, DateTime.MinValue), fromLocalDate, toLocalDate, cancellationToken);
    }

    /// <summary>Scheduled sessions of a group service that can still be joined online.</summary>
    public async Task<IReadOnlyList<PublicSession>> ListSessionsAsync(
        PublicCatalogue catalogue, PublicChoice choice, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(choice);
        var service = ServiceFor(catalogue, choice);
        var now = clock.GetUtcNow().UtcDateTime;
        var configuration = catalogue.Configuration;
        var from = Max(fromUtc, now.AddMinutes(configuration.MinNoticeMinutes));
        var to = Min(toUtc, now.AddDays(configuration.MaxAdvanceDays));
        if (to <= from)
        {
            return [];
        }

        var sessions = await repository.ListSessionsAsync(catalogue.Business.TenantId, service.ServiceId, from, to, cancellationToken).ConfigureAwait(false);
        return [.. sessions.Where(s => s.PlacesLeft >= Math.Max(1, choice.Places))];
    }

    /// <summary>Checks the choice and prices it, exactly as it would be booked now.</summary>
    public async Task<PublicQuote> QuoteAsync(PublicCatalogue catalogue, PublicChoice choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(choice);
        var service = ServiceFor(catalogue, choice);
        var configuration = catalogue.Configuration;
        var places = ValidPlaces(configuration, service, choice.Places);

        if (service.IsSession)
        {
            var session = await SessionAsync(catalogue, service, choice, cancellationToken).ConfigureAwait(false);
            if (session.PlacesLeft < places)
            {
                throw new DomainValidationException("Booking.TooManyPlaces");
            }

            var price = service.Price is { } each ? each * places : (decimal?)null;
            return new PublicQuote(service, session.StartUtc, session.EndUtc, configuration.TimeZoneId, price,
                BookingPricingService.Deposit(configuration, price), service.CurrencyCode, session.StaffName is null ? [] : [session.StaffName], session, places);
        }

        if (choice.StartUtc is not { } start)
        {
            throw new DomainValidationException("PublicBooking.ChooseTime");
        }

        start = DateTime.SpecifyKind(start, DateTimeKind.Utc);
        var zone = BookingClock.Zone(configuration.TimeZoneId);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, zone));
        var slot = (await availability.FindSlotsAsync(Request(catalogue, service, choice, DateTime.MinValue), localDate, localDate, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(s => s.StartUtc == start) ?? throw new DomainValidationException("PublicBooking.TimeTaken");
        var names = slot.StaffIds.Select(id => catalogue.Staff.FirstOrDefault(s => s.StaffId == id)?.Name).OfType<string>().ToList();
        return new PublicQuote(service, slot.StartUtc, slot.EndUtc, configuration.TimeZoneId, slot.PriceAmount,
            BookingPricingService.Deposit(configuration, slot.PriceAmount), catalogue.Business.CurrencyCode, names, null, 1);
    }

    /// <summary>
    /// Books the choice for the customer. The time, the price and every rule are checked again by the engine. A
    /// booking that needs a deposit or full payment is held as a temporary reservation and the customer is sent to
    /// Stripe Checkout on the business's account (spec §24); only the verified payment confirms it. Payment needs
    /// <paramref name="paymentUrls"/> (where Stripe returns the customer) and a business able to take payments.
    /// </summary>
    public async Task<PublicConfirmation> BookAsync(
        PublicCatalogue catalogue, PublicChoice choice, PublicDetails details, Func<long, (Uri Success, Uri Cancel)>? paymentUrls = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(details);
        var quote = await QuoteAsync(catalogue, choice, cancellationToken).ConfigureAwait(false);
        var needsPayment = quote.Deposit > 0;
        if (needsPayment && (quote.Session is not null || paymentUrls is null
                             || !await payments.CanAcceptPaymentsAsync(catalogue.Business.TenantId, cancellationToken).ConfigureAwait(false)))
        {
            // Joining a group session with a payment is not offered online yet (ADR-078).
            throw new DomainValidationException("PublicBooking.PaymentUnavailable");
        }

        var configuration = catalogue.Configuration;
        var recipientName = configuration.UsesRecipients && !string.IsNullOrWhiteSpace(choice.Recipient) ? choice.Recipient.Trim() : null;
        if (configuration.RecipientRequired && recipientName is null)
        {
            throw new DomainValidationException("Booking.RecipientRequired");
        }

        var recipientType = recipientName is null ? null : catalogue.Resolved.Capability("ServiceRecipients")?.Parameter<string>("recipientTypeKey");
        var tenantId = catalogue.Business.TenantId;
        var address = configuration.CustomerPremises ? details.Address : null;
        if (address is null && configuration.CustomerAddressRequired && quote.Session is null)
        {
            throw new DomainValidationException("Booking.AddressRequired");
        }

        var ids = await repository.SaveCustomerAsync(tenantId, new PublicCustomerInput(
            details.Name.Trim(), details.Email.Trim(), string.IsNullOrWhiteSpace(details.Phone) ? null : details.Phone.Trim(), details.Culture,
            address, recipientType, recipientName), cancellationToken).ConfigureAwait(false);
        var attendee = new BookingAttendee(ids.CustomerId, ids.ServiceRecipientId, quote.Places);

        if (quote.Session is { } session)
        {
            BookingRulesService.ValidateTiming(BookingSource.Public, session.StartUtc, clock.GetUtcNow().UtcDateTime, configuration);
            await engine.AddAttendeeAsync(tenantId, null, session.AppointmentId, attendee, BookingSource.Public, cancellationToken).ConfigureAwait(false);
            var joined = (await appointments.GetAsync(tenantId, session.AppointmentId, cancellationToken).ConfigureAwait(false))!;
            return new PublicConfirmation(session.AppointmentId, session.PublicId, joined.Appointment.BookingReference, ids.CustomerId, quote, joined.Appointment.StatusCode);
        }

        var request = Request(catalogue, quote.Service, choice, quote.StartUtc) with
        {
            Attendees = [attendee],
            AddressId = ids.AddressId,
            FieldValues = details.FieldValues,
            AsReservation = needsPayment,
        };
        var result = await engine.CreateAsync(request, cancellationToken).ConfigureAwait(false);
        var booked = quote with { Price = result.Plan.PriceAmount, EndUtc = result.Plan.EndUtc };
        var confirmation = new PublicConfirmation(result.AppointmentId, result.PublicId, result.BookingReference, ids.CustomerId, booked, result.Plan.StatusCode);
        if (!needsPayment)
        {
            return confirmation;
        }

        // The amount is the engine's, worked out again from the price it booked.
        var due = BookingPricingService.Deposit(configuration, result.Plan.PriceAmount);
        var kind = result.Plan.PriceAmount is { } total && due >= total ? "Full" : "Deposit";
        try
        {
            var (checkoutId, url) = await payments.StartCheckoutAsync(
                tenantId, result.AppointmentId, ids.CustomerId, kind, due, catalogue.Business.CurrencyCode,
                catalogue.Business.DisplayName + " · " + quote.Service.Name + " · " + result.BookingReference, details.Email.Trim(), paymentUrls!, cancellationToken)
                .ConfigureAwait(false);
            return confirmation with { PaymentCheckoutId = checkoutId, PaymentUrl = url, Quote = booked with { Deposit = due } };
        }
        catch (Exception exception) when (exception is StripeGatewayException or DomainValidationException)
        {
            await engine.ReleaseReservationAsync(tenantId, result.AppointmentId, CancellationToken.None).ConfigureAwait(false);
            throw new DomainValidationException("PublicBooking.PaymentUnavailable", exception);
        }
    }

    /// <summary>The customer's booking for the manage page; null when it is not theirs or not found.</summary>
    public async Task<PublicBookingView?> GetBookingAsync(PublicBusiness business, long appointmentId, long customerId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(business);
        var details = await appointments.GetAsync(business.TenantId, appointmentId, cancellationToken).ConfigureAwait(false);
        var attendee = details?.Attendees.Where(a => a.CustomerId == customerId).OrderBy(a => a.CancelledUtc is null ? 0 : 1).FirstOrDefault();
        if (details is null || attendee is null)
        {
            return null;
        }

        var configuration = await configurations.GetAsync(business.TenantId, cancellationToken).ConfigureAwait(false);
        var appointment = details.Appointment;
        var cancelled = attendee.CancelledUtc is not null || appointment.StatusCode == AppointmentStatusCatalogue.Cancelled;
        var cancelBy = appointment.StartUtc.AddMinutes(-configuration.CancellationNoticeMinutes);
        var open = appointment.StatusCode is not (AppointmentStatusCatalogue.Cancelled or "Completed" or "NoShow");
        var places = details.ActiveAttendees.Where(a => a.CustomerId == customerId).Sum(a => a.Places);
        return new PublicBookingView(
            appointment.BookingReference, [.. details.Services.Select(s => s.Name)], [.. details.Staff.Where(s => s.IsActive).Select(s => s.OwnerName).Distinct()],
            appointment.StartUtc, appointment.EndUtc, appointment.TimeZoneId, appointment.StatusCode,
            appointment.Capacity > 1 ? null : appointment.PriceAmount, appointment.CurrencyCode, Math.Max(places, attendee.Places), cancelled,
            !cancelled && open && clock.GetUtcNow().UtcDateTime <= cancelBy, cancelBy);
    }

    /// <summary>
    /// Cancels the customer's booking within the business's cancellation notice: their place on a group session, or
    /// the appointment itself when it is theirs alone.
    /// </summary>
    public async Task CancelAsync(PublicBusiness business, long appointmentId, long customerId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(business);
        var tenantId = business.TenantId;
        var details = await appointments.GetAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var mine = details.ActiveAttendees.Where(a => a.CustomerId == customerId).ToList();
        if (mine.Count == 0)
        {
            throw new NotFoundException();
        }

        var others = details.ActiveAttendees.Any(a => a.CustomerId != customerId);
        if (details.Appointment.Capacity > 1 || others)
        {
            var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
            if (clock.GetUtcNow().UtcDateTime > details.Appointment.StartUtc.AddMinutes(-configuration.CancellationNoticeMinutes))
            {
                throw new DomainValidationException("Booking.CancellationTooLate");
            }

            foreach (var attendee in mine)
            {
                await engine.RemoveAttendeeAsync(tenantId, null, attendee.AppointmentAttendeeId, BookingSource.Public, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        await engine.CancelAsync(tenantId, null, appointmentId, null, "CancelledByCustomer", BookingSource.Public, cancellationToken).ConfigureAwait(false);
    }

    private static PublicService ServiceFor(PublicCatalogue catalogue, PublicChoice choice) =>
        catalogue.Service(choice.Service) ?? throw new DomainValidationException("PublicBooking.ChooseService");

    private async Task<PublicSession> SessionAsync(PublicCatalogue catalogue, PublicService service, PublicChoice choice, CancellationToken cancellationToken)
    {
        if (choice.Session is not { } id)
        {
            throw new DomainValidationException("PublicBooking.ChooseSession");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var sessions = await repository.ListSessionsAsync(catalogue.Business.TenantId, service.ServiceId, now,
            now.AddDays(catalogue.Configuration.MaxAdvanceDays), cancellationToken).ConfigureAwait(false);
        var session = sessions.FirstOrDefault(s => s.PublicId == id) ?? throw new DomainValidationException("PublicBooking.TimeTaken");
        BookingRulesService.ValidateTiming(BookingSource.Public, session.StartUtc, now, catalogue.Configuration);
        return session;
    }

    private static int ValidPlaces(BookingConfiguration configuration, PublicService service, int places)
    {
        if (places < 1 || (places > 1 && !(service.IsSession && configuration.AllowMultiplePlaces)) || places > service.Capacity)
        {
            throw new DomainValidationException("Booking.PlacesInvalid");
        }

        return places;
    }

    /// <summary>The engine request for a one-to-one booking (or a probe for times when no attendee is added).</summary>
    private static BookingRequest Request(PublicCatalogue catalogue, PublicService service, PublicChoice choice, DateTime startUtc)
    {
        var configuration = catalogue.Configuration;
        var staffMember = catalogue.StaffMember(choice.Staff);
        if (choice.Staff is not null && (staffMember is null || !service.StaffIds.Contains(staffMember.StaffId)))
        {
            throw new DomainValidationException("Booking.StaffNotQualified");
        }

        if (staffMember is null && service.NeedsStaff && !configuration.AllowAnyStaff && configuration.StaffMode == AllocationMode.Required)
        {
            throw new DomainValidationException("PublicBooking.ChooseStaff");
        }

        var resource = catalogue.Resource(choice.Resource);
        if (choice.Resource is not null && (resource is null || !service.ResourceTypeIds.Contains(resource.ResourceTypeId)))
        {
            throw new DomainValidationException("Booking.ResourceNotSuitable");
        }

        int? duration = configuration.VariableDuration && configuration.CustomerSelectsDuration ? choice.Duration : null;
        return new BookingRequest
        {
            TenantId = catalogue.Business.TenantId,
            ActorUserId = null,
            Source = BookingSource.Public,
            StartUtc = startUtc,
            Services = [new BookingServiceLine(service.ServiceId, duration)],
            StaffIds = staffMember is null ? [] : [staffMember.StaffId],
            ResourceIds = resource is null ? [] : [resource.ResourceId],
        };
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
