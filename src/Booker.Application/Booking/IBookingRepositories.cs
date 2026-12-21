using Booker.Domain.Booking;

namespace Booker.Application.Booking;

/// <summary>Appointment persistence. Every write goes through a procedure that re-checks conflicts and tenancy.</summary>
public interface IAppointmentRepository
{
    Task<BookingResult> CreateAsync(BookingRequest request, AppointmentPlan plan, bool allowStaffOverlap, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(
        BookingRequest request, long appointmentId, byte[] expectedRowVersion, AppointmentPlan plan, bool replaceAttendees, bool allowStaffOverlap,
        CancellationToken cancellationToken = default);

    Task<byte[]> ChangeStatusAsync(
        int tenantId, long? actorUserId, long appointmentId, byte[]? expectedRowVersion, string toStatus, string? subStatus, string? reason,
        CancellationToken cancellationToken = default);

    Task<AppointmentDetails?> GetAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default);

    Task<long> AddAttendeeAsync(int tenantId, long? actorUserId, long appointmentId, BookingAttendee attendee, CancellationToken cancellationToken = default);

    Task RemoveAttendeeAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BookingConflict>> CheckConflictsAsync(
        int tenantId, long? excludeAppointmentId, IReadOnlyList<PlannedAllocation> staff, IReadOnlyList<PlannedAllocation> resources,
        bool allowStaffOverlap, CancellationToken cancellationToken = default);

    Task<int> ReleaseExpiredHoldsAsync(int batchSize = 100, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutboxEvent>> ListPendingOutboxAsync(long afterOutboxEventId, int maxRows, CancellationToken cancellationToken = default);
}

public interface IAvailabilityRepository
{
    Task<AvailabilityContext> GetContextAsync(
        int tenantId, TimeRange range, IReadOnlyCollection<int> staffIds, IReadOnlyCollection<int> resourceIds,
        CancellationToken cancellationToken = default);
}

public interface IAppointmentStatusRepository
{
    Task<AppointmentStatusCatalogue> GetCatalogueAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// An extension point inside the booking transaction (ARCHITECTURE §7.6, §9.3). The entitlements module registers
/// a guard that consumes the monthly appointment quota; the engine knows only this interface. A guard that throws
/// rolls the whole booking back.
/// </summary>
public interface IBookingCommandGuard
{
    Task BeforePersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default);

    Task AfterPersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default);
}

public enum BookingOperation
{
    Create,
    Update,
    ChangeStatus,
    AddAttendee,
}

public sealed record BookingCommandContext(int TenantId, BookingOperation Operation, BookingSource Source, DateTime StartUtc, string StatusCode)
{
    /// <summary>Set for AfterPersistAsync (and for every operation on an existing appointment).</summary>
    public long? AppointmentId { get; init; }
}
