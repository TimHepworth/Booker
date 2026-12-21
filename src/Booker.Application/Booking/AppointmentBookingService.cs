using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Creates, changes, moves, resizes and cancels appointments, changes their status and manages attendees
/// (ARCHITECTURE §7.2, §7.6). Orchestrates configuration, rules, allocation, pricing, command guards and the
/// transactional procedures. Knows nothing about industries: every difference comes from the configuration.
/// </summary>
public sealed class AppointmentBookingService(
    IBookingConfigurationProvider configurations,
    BookingPlanner planner,
    IAppointmentRepository appointments,
    IAppointmentStatusRepository statuses,
    ICustomFieldRepository customFields,
    IUnitOfWork unitOfWork,
    IEnumerable<IBookingCommandGuard> guards,
    TimeProvider clock)
{
    public async Task<BookingResult> CreateAsync(BookingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var configuration = await configurations.GetAsync(request.TenantId, cancellationToken).ConfigureAwait(false);
        var now = clock.GetUtcNow().UtcDateTime;
        var startUtc = Normalise(request.StartUtc);
        BookingRulesService.ValidateTiming(request.Source, startUtc, now, configuration);

        var status = request.AsReservation ? AppointmentStatusCatalogue.Reserved
            : request.Source == BookingSource.Public ? configuration.PublicInitialStatus
            : configuration.StaffInitialStatus;
        var hold = request.AsReservation ? now.AddMinutes(configuration.HoldMinutes) : (DateTime?)null;
        BookingRulesService.ValidateSubStatus(configuration, status, request.SubStatusCode);

        var basis = await planner.PrepareAsync(request, configuration, cancellationToken).ConfigureAwait(false);
        var context = await planner.LoadCalendarsAsync(request.TenantId, basis, TimeRange.FromMinutes(startUtc, basis.Lines.Sum(l => l.DurationMinutes)), cancellationToken)
            .ConfigureAwait(false);
        var plan = BookingPlanner.PlanAt(request, basis, context, startUtc, status, hold);
        var allowStaffOverlap = configuration.AllowDoubleBookingByStaff && request.Source == BookingSource.Staff;

        return await InTransactionAsync(async ct =>
        {
            var guardContext = new BookingCommandContext(request.TenantId, BookingOperation.Create, request.Source, plan.StartUtc, status);
            foreach (var guard in guards)
            {
                await guard.BeforePersistAsync(guardContext, ct).ConfigureAwait(false);
            }

            var result = await appointments.CreateAsync(request, plan, allowStaffOverlap, ct).ConfigureAwait(false);
            await SaveFieldsAsync(request, result.AppointmentId, ct).ConfigureAwait(false);

            foreach (var guard in guards)
            {
                await guard.AfterPersistAsync(guardContext with { AppointmentId = result.AppointmentId }, ct).ConfigureAwait(false);
            }

            return result;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Replaces an appointment's time, services, staff, resources and attendees in one step, with the same checks as
    /// a new booking (its own allocations do not count as conflicts). The status stays as it is.
    /// </summary>
    public async Task<byte[]> UpdateAsync(long appointmentId, byte[] expectedRowVersion, BookingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var existing = await appointments.GetAsync(request.TenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        return await ReplanAsync(existing, expectedRowVersion, request, replaceAttendees: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves an appointment (drag and drop) and optionally changes its length (resize). It keeps its staff and
    /// resources unless <paramref name="staffIds"/> or <paramref name="resourceIds"/> name new ones (a drag to
    /// another diary column); the new time must suit them, with the same checks as a new booking.
    /// </summary>
    public async Task<byte[]> RescheduleAsync(
        int tenantId, long? actorUserId, long appointmentId, byte[] expectedRowVersion, DateTime newStartUtc, int? newDurationMinutes = null,
        BookingSource source = BookingSource.Staff, bool ignoreWorkingHours = false, IReadOnlyList<int>? staffIds = null,
        IReadOnlyList<int>? resourceIds = null, CancellationToken cancellationToken = default)
    {
        var existing = await appointments.GetAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var services = existing.Services.Select(s => new BookingServiceLine(s.ServiceId, s.DurationMinutes)).ToList();
        if (newDurationMinutes is { } duration)
        {
            // A resize changes the last service; the others keep their length.
            var lastLength = duration - services.Take(services.Count - 1).Sum(s => s.DurationMinutes ?? 0);
            if (lastLength < 5)
            {
                throw new DomainValidationException("Booking.DurationInvalid");
            }

            services[^1] = services[^1] with { DurationMinutes = lastLength };
        }

        var fieldValues = await customFields.ListValuesAsync(tenantId, FieldEntity.Appointment, appointmentId, cancellationToken).ConfigureAwait(false);
        var request = new BookingRequest
        {
            TenantId = tenantId,
            ActorUserId = actorUserId,
            Source = source,
            StartUtc = newStartUtc,
            Services = services,
            Attendees = [.. existing.ActiveAttendees.Select(a => new BookingAttendee(a.CustomerId, a.ServiceRecipientId, a.Places))],
            StaffIds = staffIds ?? [.. existing.Staff.Select(s => s.OwnerId).Distinct()],
            ResourceIds = resourceIds ?? [.. existing.Resources.Select(r => r.OwnerId).Distinct()],
            LocationId = existing.Appointment.LocationId,
            AddressId = existing.Appointment.AddressId,
            Capacity = existing.Appointment.Capacity,
            Title = existing.Appointment.Title,
            InternalNotes = existing.Appointment.InternalNotes,
            FieldValues = fieldValues,
            IgnoreWorkingHours = ignoreWorkingHours,
        };
        return await ReplanAsync(existing, expectedRowVersion, request, replaceAttendees: false, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> ChangeStatusAsync(
        int tenantId, long? actorUserId, long appointmentId, byte[]? expectedRowVersion, string toStatus, string? subStatus = null, string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        BookingRulesService.ValidateSubStatus(configuration, toStatus, subStatus);
        var catalogue = await statuses.GetCatalogueAsync(cancellationToken).ConfigureAwait(false);
        if (catalogue.Find(toStatus) is null)
        {
            throw new DomainValidationException("Booking.StatusInvalid");
        }

        return await appointments.ChangeStatusAsync(tenantId, actorUserId, appointmentId, expectedRowVersion, toStatus, subStatus, reason, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Cancels an appointment. Customers must respect the business's cancellation notice; staff need not.</summary>
    public async Task<byte[]> CancelAsync(
        int tenantId, long? actorUserId, long appointmentId, byte[]? expectedRowVersion, string? reason = null,
        BookingSource source = BookingSource.Staff, CancellationToken cancellationToken = default)
    {
        if (source == BookingSource.Public)
        {
            var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
            var existing = await appointments.GetAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
            if (clock.GetUtcNow().UtcDateTime > existing.Appointment.StartUtc.AddMinutes(-configuration.CancellationNoticeMinutes))
            {
                throw new DomainValidationException("Booking.CancellationTooLate");
            }
        }

        return await appointments.ChangeStatusAsync(tenantId, actorUserId, appointmentId, expectedRowVersion, AppointmentStatusCatalogue.Cancelled, null, reason,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Payment succeeded: the temporary reservation becomes a booking with the business's public initial status.</summary>
    public async Task<byte[]> ConfirmReservationAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return await appointments.ChangeStatusAsync(tenantId, null, appointmentId, null, configuration.PublicInitialStatus, null, null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Payment failed or was abandoned: the reservation is released at once.</summary>
    public Task<byte[]> ReleaseReservationAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default) =>
        appointments.ChangeStatusAsync(tenantId, null, appointmentId, null, AppointmentStatusCatalogue.Cancelled, null, "ReservationReleased", cancellationToken);

    /// <summary>Books places on a group session.</summary>
    public async Task<long> AddAttendeeAsync(
        int tenantId, long? actorUserId, long appointmentId, BookingAttendee attendee, BookingSource source = BookingSource.Staff,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attendee);
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        BookingRulesService.ValidateAttendees([attendee], configuration, source == BookingSource.Staff);
        var existing = await appointments.GetAsync(tenantId, appointmentId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        if (existing.ActiveAttendees.Any(a => a.CustomerId == attendee.CustomerId))
        {
            throw new DomainValidationException("Booking.DuplicateAttendee");
        }

        return await InTransactionAsync(async ct =>
        {
            var guardContext = new BookingCommandContext(tenantId, BookingOperation.AddAttendee, source, existing.Appointment.StartUtc, existing.Appointment.StatusCode)
            {
                AppointmentId = appointmentId,
            };
            foreach (var guard in guards)
            {
                await guard.BeforePersistAsync(guardContext, ct).ConfigureAwait(false);
            }

            var id = await appointments.AddAttendeeAsync(tenantId, actorUserId, appointmentId, attendee, ct).ConfigureAwait(false);
            foreach (var guard in guards)
            {
                await guard.AfterPersistAsync(guardContext, ct).ConfigureAwait(false);
            }

            return id;
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task RemoveAttendeeAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, CancellationToken cancellationToken = default) =>
        appointments.RemoveAttendeeAsync(tenantId, actorUserId, appointmentAttendeeId, cancellationToken);

    private async Task<byte[]> ReplanAsync(AppointmentDetails existing, byte[] expectedRowVersion, BookingRequest request, bool replaceAttendees, CancellationToken cancellationToken)
    {
        var configuration = await configurations.GetAsync(request.TenantId, cancellationToken).ConfigureAwait(false);
        var startUtc = Normalise(request.StartUtc);
        BookingRulesService.ValidateTiming(request.Source, startUtc, clock.GetUtcNow().UtcDateTime, configuration);

        var basis = await planner.PrepareAsync(request, configuration, cancellationToken).ConfigureAwait(false);
        var context = await planner.LoadCalendarsAsync(request.TenantId, basis, TimeRange.FromMinutes(startUtc, basis.Lines.Sum(l => l.DurationMinutes)), cancellationToken)
            .ConfigureAwait(false);
        context.ExcludeAppointmentId = existing.Appointment.AppointmentId;
        var plan = BookingPlanner.PlanAt(request, basis, context, startUtc, existing.Appointment.StatusCode, existing.Appointment.HoldExpiresUtc);
        var allowStaffOverlap = configuration.AllowDoubleBookingByStaff && request.Source == BookingSource.Staff;

        return await InTransactionAsync(async ct =>
        {
            var guardContext = new BookingCommandContext(request.TenantId, BookingOperation.Update, request.Source, plan.StartUtc, plan.StatusCode)
            {
                AppointmentId = existing.Appointment.AppointmentId,
            };
            foreach (var guard in guards)
            {
                await guard.BeforePersistAsync(guardContext, ct).ConfigureAwait(false);
            }

            var rowVersion = await appointments.UpdateAsync(request, existing.Appointment.AppointmentId, expectedRowVersion, plan, replaceAttendees, allowStaffOverlap, ct)
                .ConfigureAwait(false);
            if (replaceAttendees)
            {
                await SaveFieldsAsync(request, existing.Appointment.AppointmentId, ct).ConfigureAwait(false);
            }

            foreach (var guard in guards)
            {
                await guard.AfterPersistAsync(guardContext, ct).ConfigureAwait(false);
            }

            return rowVersion;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveFieldsAsync(BookingRequest request, long appointmentId, CancellationToken cancellationToken)
    {
        foreach (var value in request.FieldValues)
        {
            await customFields.SetValueAsync(request.TenantId, appointmentId, value, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        if (unitOfWork.IsActive)
        {
            return await work(cancellationToken).ConfigureAwait(false);
        }

        await unitOfWork.BeginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await work(cancellationToken).ConfigureAwait(false);
            await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Appointments start on a whole minute, in UTC.</summary>
    private static DateTime Normalise(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, DateTimeKind.Utc);
    }
}
