using Booker.Application.Configuration;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;

namespace Booker.Application.Booking;

public enum BookingSource
{
    // Staff: a member of the business. Public: a customer. Recurrence: the next occurrence of a series made by the
    // horizon job with no member acting; it repeats what staff booked, so it has staff allowances (see IsStaffLike).
    // Api: reserved for Phase 14.
    Staff,
    Public,
    Recurrence,
    Api,
}

public static class BookingSourceExtensions
{
    /// <summary>Staff bookings, and occurrences that repeat a staff booking, may use staff-only choices (durations, fields, places).</summary>
    public static bool IsStaffLike(this BookingSource source) => source is BookingSource.Staff or BookingSource.Recurrence;
}

/// <summary>One service on a booking, with a chosen duration when the business allows variable durations.</summary>
public sealed record BookingServiceLine(int ServiceId, int? DurationMinutes = null);

/// <summary>A customer attending, optionally with the service recipient (pet, vehicle, student…) the booking is for.</summary>
public sealed record BookingAttendee(long CustomerId, long? ServiceRecipientId = null, int Places = 1);

/// <summary>
/// A request to book. Staff and resources may be named (the customer or receptionist chose them) or left empty
/// for the engine to choose ("any"). Prices are never part of a request: the engine calculates them.
/// </summary>
public sealed record BookingRequest
{
    public required int TenantId { get; init; }

    /// <summary>The member making the booking; null for a public booking.</summary>
    public long? ActorUserId { get; init; }

    public BookingSource Source { get; init; } = BookingSource.Staff;

    public required DateTime StartUtc { get; init; }

    public required IReadOnlyList<BookingServiceLine> Services { get; init; }

    public IReadOnlyList<BookingAttendee> Attendees { get; init; } = [];

    public IReadOnlyList<int> StaffIds { get; init; } = [];

    public IReadOnlyList<int> ResourceIds { get; init; } = [];

    public int? LocationId { get; init; }

    /// <summary>Where the appointment happens when it is at the customer's premises (defaults to the customer's address).</summary>
    public long? AddressId { get; init; }

    /// <summary>Places on a group session; null = the service's capacity.</summary>
    public int? Capacity { get; init; }

    public string? SubStatusCode { get; init; }

    /// <summary>Hold the time as a temporary reservation (for payment) instead of booking it outright.</summary>
    public bool AsReservation { get; init; }

    public string? Title { get; init; }

    public string? InternalNotes { get; init; }

    /// <summary>Values of the business's appointment custom fields.</summary>
    public IReadOnlyList<CustomFieldValue> FieldValues { get; init; } = [];

    /// <summary>
    /// Staff only: book outside working or opening hours (the diary's "book anyway"). Never skips the conflict check.
    /// </summary>
    public bool IgnoreWorkingHours { get; init; }
}

/// <summary>A service as the engine plans it: when it runs within the appointment and what it costs.</summary>
public sealed record PlannedService(
    int SequenceNo, int ServiceId, string Name, int StartOffsetMinutes, int DurationMinutes, int PreparationMinutes,
    int CleanupMinutes, PricingMode PricingMode, decimal? PriceAmount);

/// <summary>A staff member or resource held for a span of the appointment; the block includes buffers and travel.</summary>
public sealed record PlannedAllocation(int OwnerId, int SequenceNo, int Quantity, TimeRange Span, TimeRange Block);

/// <summary>Everything the engine decided for a booking, before it is stored.</summary>
public sealed record AppointmentPlan(
    DateTime StartUtc,
    DateTime EndUtc,
    string TimeZoneId,
    int? LocationId,
    long? AddressId,
    int Capacity,
    string StatusCode,
    DateTime? HoldExpiresUtc,
    decimal? PriceAmount,
    decimal DepositAmount,
    string CurrencyCode,
    IReadOnlyList<PlannedService> Services,
    IReadOnlyList<PlannedAllocation> Staff,
    IReadOnlyList<PlannedAllocation> Resources);

public sealed record BookingResult(long AppointmentId, Guid PublicId, string BookingReference, byte[] RowVersion, AppointmentPlan Plan);

// ---------------------------------------------------------------- Stored appointments

public sealed record AppointmentAllocation(int OwnerId, string OwnerName, int SequenceNo, int Quantity, TimeRange Span, TimeRange Block, bool IsActive);

public sealed record AppointmentAttendeeRecord(
    long AppointmentAttendeeId, long CustomerId, string CustomerName, long? ServiceRecipientId, bool IsPrimary, int Places,
    string? AttendanceStatus, DateTime BookedUtc, DateTime? CancelledUtc)
{
    /// <summary>The customer package whose sessions paid for this place.</summary>
    public long? CustomerPackageId { get; init; }
}

public sealed record AppointmentStatusChange(string? From, string To, string? SubStatus, string? Reason, DateTime ChangedUtc, long? ChangedByUserId);

public sealed record Appointment(
    long AppointmentId, Guid PublicId, string BookingReference, int? LocationId, long? AddressId, DateTime StartUtc, DateTime EndUtc,
    string TimeZoneId, string StatusCode, string? SubStatusCode, int Capacity, decimal? PriceAmount, string CurrencyCode,
    decimal DepositAmount, DateTime? HoldExpiresUtc, BookingSource Source, string? Title, string? InternalNotes, DateTime CreatedUtc,
    long? CreatedByUserId, byte[] RowVersion)
{
    /// <summary>The recurring series the appointment belongs to, if any.</summary>
    public long? RecurrenceRuleId { get; init; }

    /// <summary>The local date this appointment stands for in its series (it keeps it when moved to another day).</summary>
    public DateOnly? OccurrenceLocalDate { get; init; }
}

public sealed record AppointmentDetails(
    Appointment Appointment,
    IReadOnlyList<PlannedService> Services,
    IReadOnlyList<AppointmentAllocation> Staff,
    IReadOnlyList<AppointmentAllocation> Resources,
    IReadOnlyList<AppointmentAttendeeRecord> Attendees,
    IReadOnlyList<AppointmentStatusChange> History)
{
    public IEnumerable<AppointmentAttendeeRecord> ActiveAttendees => Attendees.Where(a => a.CancelledUtc is null);
}

/// <summary>A conflict found by the advisory pre-check.</summary>
public sealed record BookingConflict(string OwnerKind, int OwnerId, bool IsCapacity);

public sealed record OutboxEvent(long OutboxEventId, int TenantId, string EventType, string AggregateType, long AggregateId, string? PayloadJson, DateTime CreatedUtc);
