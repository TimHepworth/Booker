using Booker.Application.Abstractions;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Waiting lists (capability WaitingList). Customers wait for places on a full session or for a service in a time
/// window. When places or time are freed (a cancellation, a place given up) they are offered in the order customers
/// joined, automatically when the business allows it; an offer expires after the configured minutes and passes on.
/// Accepting books through the engine, so capacity and conflicts are checked again.
/// </summary>
public sealed class WaitingListService(
    IBookingConfigurationProvider configurations,
    IWaitingListRepository entries,
    IAppointmentRepository appointments,
    AppointmentBookingService booking,
    IUnitOfWork unitOfWork)
{
    public async Task<long> JoinAsync(
        int tenantId, long? actorUserId, WaitingListRequest request, BookingSource source = BookingSource.Staff, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var configuration = await EnabledAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (request.Places < 1 || (request.Places > 1 && source != BookingSource.Staff && !configuration.AllowMultiplePlaces))
        {
            throw new DomainValidationException("Booking.PlacesInvalid");
        }

        return await entries.AddAsync(tenantId, actorUserId, request, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<WaitingListEntry>> ListOpenAsync(int tenantId, long? appointmentId = null, CancellationToken cancellationToken = default) =>
        entries.ListOpenAsync(tenantId, appointmentId, cancellationToken);

    /// <summary>Offers what an appointment has free now (to one entry, or in joining order). Staff use it when offers are not automatic.</summary>
    public async Task<IReadOnlyList<long>> OfferAsync(int tenantId, long appointmentId, long? onlyEntryId = null, CancellationToken cancellationToken = default)
    {
        var configuration = await EnabledAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return await entries.OfferAsync(tenantId, appointmentId, configuration.WaitingListOfferMinutes, onlyEntryId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The customer takes an offer: their places are booked on the session, or the freed time is booked for them with
    /// the same staff, resources and location; then the entry is closed. Fails cleanly when the offer has expired or
    /// the places or time have gone in the meantime.
    /// </summary>
    public async Task<long> AcceptAsync(int tenantId, long? actorUserId, long waitingListEntryId, BookingSource source = BookingSource.Staff,
        CancellationToken cancellationToken = default)
    {
        await EnabledAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var entry = await entries.GetAsync(tenantId, waitingListEntryId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        if (entry.Status != WaitingListStatus.Offered || entry.OfferedAppointmentId is not { } offeredId)
        {
            throw new DomainValidationException("WaitingList.StatusInvalid");
        }

        BookingRequest? request = null;
        if (entry.AppointmentId is null)
        {
            var freed = await appointments.GetAsync(tenantId, offeredId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
            var line = freed.Services.FirstOrDefault(s => s.ServiceId == entry.ServiceId) ?? throw new DomainValidationException("WaitingList.StatusInvalid");
            request = new BookingRequest
            {
                TenantId = tenantId,
                ActorUserId = actorUserId,
                Source = source,
                StartUtc = freed.Appointment.StartUtc.AddMinutes(line.StartOffsetMinutes),
                Services = [new BookingServiceLine(line.ServiceId, line.DurationMinutes)],
                Attendees = [new BookingAttendee(entry.CustomerId, null, entry.Places)],
                StaffIds = [.. freed.Staff.Where(s => s.SequenceNo == line.SequenceNo).Select(s => s.OwnerId).Distinct()],
                ResourceIds = [.. freed.Resources.Where(r => r.SequenceNo == line.SequenceNo).Select(r => r.OwnerId).Distinct()],
                LocationId = freed.Appointment.LocationId,
            };
        }

        return await unitOfWork.InTransactionAsync(async ct =>
        {
            long appointmentId;
            if (request is null)
            {
                await booking.AddAttendeeAsync(tenantId, actorUserId, offeredId, new BookingAttendee(entry.CustomerId, null, entry.Places), source, ct)
                    .ConfigureAwait(false);
                appointmentId = offeredId;
            }
            else
            {
                appointmentId = (await booking.CreateAsync(request, ct).ConfigureAwait(false)).AppointmentId;
            }

            await entries.CloseAsync(tenantId, actorUserId, waitingListEntryId, WaitingListStatus.Offered, WaitingListStatus.Accepted, appointmentId, ct)
                .ConfigureAwait(false);
            return appointmentId;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The customer turns an offer down, or staff take them off the list. A declined offer passes to the next customer.</summary>
    public async Task CloseAsync(int tenantId, long? actorUserId, long waitingListEntryId, string status, CancellationToken cancellationToken = default)
    {
        if (status is not (WaitingListStatus.Declined or WaitingListStatus.Removed))
        {
            throw new DomainValidationException("WaitingList.StatusInvalid");
        }

        var entry = await entries.GetAsync(tenantId, waitingListEntryId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        await unitOfWork.InTransactionAsync(async ct =>
        {
            await entries.CloseAsync(tenantId, actorUserId, waitingListEntryId, entry.Status, status, null, ct).ConfigureAwait(false);
            if (entry.Status == WaitingListStatus.Offered && entry.OfferedAppointmentId is { } offered)
            {
                await OfferFreedAsync(tenantId, offered, ct).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Offers that ran out pass to the next customers (background job). Returns how many offers expired.</summary>
    public async Task<int> ExpireOffersAsync(CancellationToken cancellationToken = default)
    {
        var expired = await entries.ExpireOffersAsync(100, cancellationToken).ConfigureAwait(false);
        foreach (var offer in expired)
        {
            await OfferFreedAsync(offer.TenantId, offer.AppointmentId, cancellationToken).ConfigureAwait(false);
        }

        return expired.Count;
    }

    private async Task OfferFreedAsync(int tenantId, long appointmentId, CancellationToken cancellationToken)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (configuration.WaitingList && configuration.WaitingListAutoOffer)
        {
            await entries.OfferAsync(tenantId, appointmentId, configuration.WaitingListOfferMinutes, null, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<BookingConfiguration> EnabledAsync(int tenantId, CancellationToken cancellationToken)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return configuration.WaitingList ? configuration : throw new DomainValidationException("WaitingList.Disabled");
    }
}

/// <summary>
/// When a booking command frees time or places (a cancellation, an attendee taken off), offers them to the waiting
/// list in the same transaction, when the business runs waiting lists with automatic offers.
/// </summary>
public sealed class WaitingListOfferGuard(IBookingConfigurationProvider configurations, IWaitingListRepository entries) : IBookingCommandGuard
{
    public Task BeforePersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task AfterPersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.FreesCapacity || context.AppointmentId is not { } appointmentId)
        {
            return;
        }

        var configuration = await configurations.GetAsync(context.TenantId, cancellationToken).ConfigureAwait(false);
        if (configuration.WaitingList && configuration.WaitingListAutoOffer)
        {
            await entries.OfferAsync(context.TenantId, appointmentId, configuration.WaitingListOfferMinutes, null, cancellationToken).ConfigureAwait(false);
        }
    }
}
