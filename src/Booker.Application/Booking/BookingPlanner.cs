using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>The services, resources and fields of a booking, loaded once and reused for every candidate time.</summary>
public sealed record BookingBasis(
    BookingConfiguration Configuration,
    IReadOnlyList<PlanLine> Lines,
    IReadOnlyList<Resource> Resources,
    int? LocationId,
    string TimeZoneId,
    long? AddressId,
    int Capacity,
    int? AttendeeCount,
    IReadOnlyList<int> CandidateStaffIds,
    IReadOnlyList<int> CandidateResourceIds,
    IReadOnlyList<ResourceCombination>? Combinations = null);

/// <summary>
/// Plans a booking: loads what it needs, validates it, builds requirements, allocates staff and resources against
/// their calendars and prices it. Shared by creating, moving and searching for free times, so all three agree.
/// </summary>
public sealed class BookingPlanner(
    IServiceRepository services,
    IResourceRepository resources,
    ILocationRepository locations,
    ICustomerRepository customers,
    ICustomFieldRepository customFields,
    IAvailabilityRepository availability,
    IServiceAreaRepository serviceAreas,
    IResourceCombinationRepository combinations)
{
    /// <summary>The widest blocked interval around an appointment (buffers and travel), used to size calendar reads.</summary>
    private static readonly TimeSpan CalendarMargin = TimeSpan.FromDays(1);

    /// <param name="probe">
    /// An availability search made before the customer has given their details (public booking): no attendee, address
    /// or answers to the appointment's fields are needed yet. The booking itself is always prepared without it, so
    /// every rule is applied when the customer confirms.
    /// </param>
    public async Task<BookingBasis> PrepareAsync(BookingRequest request, BookingConfiguration configuration, CancellationToken cancellationToken, bool probe = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(configuration);
        BookingRulesService.ValidateShape(request, configuration);

        var lines = new List<PlanLine>(request.Services.Count);
        foreach (var line in request.Services)
        {
            var details = await services.GetAsync(request.TenantId, line.ServiceId, cancellationToken).ConfigureAwait(false)
                ?? throw new NotFoundException();
            if (!details.Service.IsActive)
            {
                throw new NotFoundException();
            }

            if (request.Source == BookingSource.Public && !details.Service.IsOnlineBookable)
            {
                throw new DomainValidationException("Booking.ServiceNotOnline");
            }

            if (!configuration.GroupSessions && details.Service.Capacity > 1)
            {
                details = details with { Service = details.Service with { Capacity = 1 } };
            }

            lines.Add(new PlanLine(details, BookingRulesService.Duration(configuration, details.Service, line.DurationMinutes, request.Source)));
        }

        var capacity = BookingRulesService.Capacity(configuration, request.Capacity, lines, request.Attendees, probe);

        int? attendeeCount = null;
        if (!probe || request.FieldValues.Count > 0)
        {
            var fieldDefinitions = await customFields.ListAsync(request.TenantId, FieldEntity.Appointment, cancellationToken).ConfigureAwait(false);
            attendeeCount = BookingRulesService.ValidateFields(fieldDefinitions, request.FieldValues, request.Source);
        }

        // Where: the named location, or the business's only location.
        var locationId = request.LocationId;
        string timeZoneId = configuration.TimeZoneId;
        var allLocations = await locations.ListAsync(request.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (locationId is null && allLocations.Count(l => l.IsActive) == 1)
        {
            locationId = allLocations.Single(l => l.IsActive).LocationId;
        }

        if (locationId is not null)
        {
            var location = allLocations.FirstOrDefault(l => l.LocationId == locationId && l.IsActive) ?? throw new NotFoundException();
            timeZoneId = location.TimeZoneId;
        }

        var addressId = await AddressAsync(request, configuration, probe, cancellationToken).ConfigureAwait(false);

        // Mobile staff: only those who cover the area the address is in, with that area's travel time.
        if (configuration.ServiceAreas && addressId is { } address)
        {
            var area = await serviceAreas.MatchAsync(request.TenantId, address, cancellationToken).ConfigureAwait(false)
                ?? throw new DomainValidationException("Booking.OutsideServiceArea");
            if (request.StaffIds.Any(id => !area.StaffIds.Contains(id)))
            {
                throw new DomainValidationException("Booking.StaffOutsideArea");
            }

            lines = [.. lines.Select(l => l with
            {
                Details = l.Details with { StaffOptions = [.. l.Details.StaffOptions.Where(o => area.StaffIds.Contains(o.StaffId))] },
            })];
            if (configuration.TravelPerServiceArea && area.TravelMinutes is { } travel)
            {
                configuration = configuration with { TravelMinutes = travel };
            }
        }

        var needsResources = lines.Any(l => l.Details.Requirements.Any(r => r.Kind == RequirementKind.Resource)) && configuration.ResourceMode != AllocationMode.None;
        var resourceList = needsResources
            ? await resources.ListAsync(request.TenantId, cancellationToken: cancellationToken).ConfigureAwait(false)
            : [];
        var typeIds = lines.SelectMany(l => l.Details.Requirements).Where(r => r.ResourceTypeId is not null).Select(r => r.ResourceTypeId!.Value).ToHashSet();

        if (request.ResourceIds.Any(id => !resourceList.Any(r => r.ResourceId == id && typeIds.Contains(r.ResourceTypeId))))
        {
            throw new DomainValidationException("Booking.ResourceNotSuitable");
        }

        var staffIds = lines.SelectMany(l => l.Details.StaffOptions.Select(o => o.StaffId)).Concat(request.StaffIds).Distinct().ToList();
        var resourceIds = resourceList.Where(r => typeIds.Contains(r.ResourceTypeId)).Select(r => r.ResourceId).ToList();
        IReadOnlyList<ResourceCombination> combinationList = needsResources && configuration.AllowResourceCombinations
            ? [.. (await combinations.ListAsync(request.TenantId, cancellationToken).ConfigureAwait(false)).Where(c => c.IsActive && typeIds.Contains(c.ResourceTypeId))]
            : [];

        return new BookingBasis(configuration, lines, resourceList, locationId, timeZoneId, addressId, capacity, attendeeCount, staffIds, resourceIds,
            combinationList);
    }

    public Task<AvailabilityContext> LoadCalendarsAsync(int tenantId, BookingBasis basis, TimeRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(basis);
        return availability.GetContextAsync(tenantId, new TimeRange(range.Start - CalendarMargin, range.End + CalendarMargin),
            basis.CandidateStaffIds, basis.CandidateResourceIds, cancellationToken);
    }

    /// <summary>Plans the booking at one start time against already-loaded calendars. Throws when it does not fit.</summary>
    public static AppointmentPlan PlanAt(
        BookingRequest request, BookingBasis basis, AvailabilityContext context, DateTime startUtc, string statusCode, DateTime? holdExpiresUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(basis);
        ArgumentNullException.ThrowIfNull(context);
        var configuration = basis.Configuration;
        var (plannedServices, requirements) = BookingRequirementBuilder.Build(configuration, startUtc, basis.Lines);
        var endUtc = startUtc.AddMinutes(BookingRequirementBuilder.LengthMinutes(configuration, basis.Lines));
        var checkHours = !(request.IgnoreWorkingHours && request.Source == BookingSource.Staff);

        if (checkHours && basis.LocationId is { } locationId && !context.LocationOpen(locationId, new TimeRange(startUtc, endUtc)))
        {
            throw new DomainValidationException("Booking.LocationClosed");
        }

        var allowStaffOverlap = configuration.AllowDoubleBookingByStaff && request.Source == BookingSource.Staff;
        var input = new AllocationInput(configuration, basis.Lines, basis.Resources, basis.LocationId, basis.TimeZoneId,
            request.StaffIds, request.ResourceIds, checkHours, allowStaffOverlap, basis.AttendeeCount ?? 0, basis.Combinations ?? []);
        var allocation = ResourceAllocationService.Allocate(input, requirements, context);

        // An attendee-count field must fit the space it is booked into (the spaces of a combination together), or the
        // service capacity when there is none.
        if (basis.AttendeeCount is { } attendees)
        {
            var spaces = allocation.Resources.Where(a => context.Resources.TryGetValue(a.OwnerId, out var r) && !r.IsPooled)
                .GroupBy(a => (a.SequenceNo, a.Span))
                .Select(g => allocation.Combined.Contains(g.Key.SequenceNo)
                    ? g.Sum(a => context.Resources[a.OwnerId].Capacity)
                    : g.Min(a => context.Resources[a.OwnerId].Capacity))
                .ToList();
            var limit = spaces.Count > 0 ? spaces.Min() : basis.Lines.Max(l => l.Details.Service.Capacity);
            if (attendees > limit)
            {
                throw new DomainValidationException("Booking.TooManyAttendees");
            }
        }

        var (pricedServices, total, deposit) = BookingPricingService.Price(configuration, basis.Lines, plannedServices, allocation.Staff, allocation.Resources);

        return new AppointmentPlan(startUtc, endUtc, basis.TimeZoneId, basis.LocationId, basis.AddressId, basis.Capacity, statusCode, holdExpiresUtc,
            total, deposit, configuration.CurrencyCode, pricedServices, allocation.Staff, allocation.Resources);
    }

    private async Task<long?> AddressAsync(BookingRequest request, BookingConfiguration configuration, bool probe, CancellationToken cancellationToken)
    {
        if (!configuration.CustomerPremises)
        {
            return request.AddressId;
        }

        var addressId = request.AddressId;
        if (addressId is null && request.Attendees.Count > 0)
        {
            var customer = await customers.GetAsync(request.TenantId, request.Attendees[0].CustomerId, false, cancellationToken).ConfigureAwait(false);
            addressId = customer?.Customer.AddressId;
        }

        if (addressId is null && configuration.CustomerAddressRequired && !probe)
        {
            throw new DomainValidationException("Booking.AddressRequired");
        }

        return addressId;
    }
}
