using Booker.Application.Abstractions;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Attendance (capability AttendanceTracking) and linked appointments (capability LinkedAppointments): small
/// additions around the engine that only read the business's configuration.
/// </summary>
public sealed class AppointmentExtrasService(
    IBookingConfigurationProvider configurations,
    IAttendanceRepository attendance,
    IAppointmentLinkRepository links,
    AppointmentBookingService booking,
    IUnitOfWork unitOfWork)
{
    /// <summary>Records whether an attendee came, with one of the values the business uses (null clears it).</summary>
    public async Task SetAttendanceAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, string? status, CancellationToken cancellationToken = default)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (configuration.AttendanceStatuses.Count == 0)
        {
            throw new DomainValidationException("Attendance.Disabled");
        }

        if (status is not null && !configuration.AttendanceStatuses.Contains(status))
        {
            throw new DomainValidationException("Attendance.StatusInvalid");
        }

        await attendance.SetAsync(tenantId, actorUserId, appointmentAttendeeId, status, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<AppointmentLink>> ListLinksAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default) =>
        links.ListAsync(tenantId, appointmentId, cancellationToken);

    /// <summary>Books an appointment linked to an existing one (a follow-up, a collection) in one transaction.</summary>
    public async Task<BookingResult> BookLinkedAsync(long fromAppointmentId, string linkKind, BookingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await ValidateKindAsync(request.TenantId, linkKind, cancellationToken).ConfigureAwait(false);
        return await unitOfWork.InTransactionAsync(async ct =>
        {
            var created = await booking.CreateAsync(request, ct).ConfigureAwait(false);
            await links.AddAsync(request.TenantId, request.ActorUserId, fromAppointmentId, created.AppointmentId, linkKind, ct).ConfigureAwait(false);
            return created;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Links two existing appointments.</summary>
    public async Task<long> LinkAsync(int tenantId, long? actorUserId, long fromAppointmentId, long toAppointmentId, string linkKind, CancellationToken cancellationToken = default)
    {
        await ValidateKindAsync(tenantId, linkKind, cancellationToken).ConfigureAwait(false);
        return await links.AddAsync(tenantId, actorUserId, fromAppointmentId, toAppointmentId, linkKind, cancellationToken).ConfigureAwait(false);
    }

    private async Task ValidateKindAsync(int tenantId, string linkKind, CancellationToken cancellationToken)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (configuration.LinkKinds.Count == 0)
        {
            throw new DomainValidationException("Links.Disabled");
        }

        if (!configuration.LinkKinds.Contains(linkKind))
        {
            throw new DomainValidationException("Links.KindInvalid");
        }
    }
}

/// <summary>
/// Periodic booking housekeeping, run by the web host's background worker: releases expired payment holds, passes
/// expired waiting-list offers on, and extends recurring series to their horizon. Each step is bounded per run.
/// </summary>
public sealed class BookingMaintenanceService(
    IAppointmentRepository appointments,
    IRecurrenceRepository recurrences,
    RecurrenceService recurrence,
    WaitingListService waitingLists,
    TimeProvider clock)
{
    public sealed record Outcome(int HoldsReleased, int OffersExpired, int SeriesExtended, int OccurrencesCreated, int Conflicts);

    public async Task<Outcome> RunAsync(CancellationToken cancellationToken = default)
    {
        var released = await appointments.ReleaseExpiredHoldsAsync(100, cancellationToken).ConfigureAwait(false);
        var expired = await waitingLists.ExpireOffersAsync(cancellationToken).ConfigureAwait(false);

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var due = await recurrences.ListDueAsync(today, 50, cancellationToken).ConfigureAwait(false);
        int created = 0, conflicts = 0;
        foreach (var rule in due)
        {
            var result = await recurrence.MaterialiseAsync(rule.TenantId, null, rule.RecurrenceRuleId, cancellationToken).ConfigureAwait(false);
            created += result.Created.Count;
            conflicts += result.Conflicts.Count;
        }

        return new Outcome(released, expired, due.Count, created, conflicts);
    }
}
