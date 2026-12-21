namespace Booker.Domain.Exceptions;

/// <summary>Base type for expected, user-explainable failures. Messages are reason codes, not UI text.</summary>
public abstract class BookerException : Exception
{
    protected BookerException(string reasonCode, Exception? inner = null)
        : base(reasonCode, inner)
    {
        ReasonCode = reasonCode;
    }

    /// <summary>Stable code used to look up a localised message.</summary>
    public string ReasonCode { get; }
}

public sealed class DomainValidationException(string reasonCode, Exception? inner = null) : BookerException(reasonCode, inner);

public sealed class TenantAccessDeniedException(Exception? inner = null) : BookerException("TenantAccessDenied", inner);

public sealed class NotFoundException(Exception? inner = null) : BookerException("NotFound", inner);

public sealed class ConcurrencyConflictException(Exception? inner = null) : BookerException("ConcurrencyConflict", inner);

public sealed class DuplicateKeyException(string constraintName, Exception? inner = null) : BookerException("Duplicate", inner)
{
    public string ConstraintName { get; } = constraintName;
}

/// <summary>A published record (such as a template version) cannot be changed (SQL error 50410).</summary>
public sealed class ImmutableRecordException(Exception? inner = null) : BookerException("ImmutableRecord", inner);

/// <summary>A staff member or resource is already taken for that time (SQL error 51001).</summary>
public sealed class BookingConflictException(string ownerKind, int ownerId, Exception? inner = null) : BookerException("Booking.Conflict", inner)
{
    /// <summary>"Staff" or "Resource".</summary>
    public string OwnerKind { get; } = ownerKind;

    public int OwnerId { get; } = ownerId;
}

/// <summary>A group session or pooled resource has no room left (SQL error 51002).</summary>
public sealed class CapacityExceededException(string ownerKind, long ownerId, Exception? inner = null) : BookerException("Booking.CapacityExceeded", inner)
{
    /// <summary>"Resource" or "Appointment" (places on a group session).</summary>
    public string OwnerKind { get; } = ownerKind;

    public long OwnerId { get; } = ownerId;
}

/// <summary>The status change is not allowed (SQL error 51003).</summary>
public sealed class InvalidStatusTransitionException(string from, string to, Exception? inner = null) : BookerException("Booking.InvalidStatusTransition", inner)
{
    public string From { get; } = from;

    public string To { get; } = to;
}

/// <summary>A temporary reservation expired and its time was taken (SQL error 51004).</summary>
public sealed class ReservationExpiredException(Exception? inner = null) : BookerException("Booking.ReservationExpired", inner);

/// <summary>The SMS wallet has too few available credits (SQL error 53001).</summary>
public sealed class InsufficientSmsCreditException(Exception? inner = null) : BookerException("Sms.InsufficientCredits", inner);

/// <summary>An idempotency key was reused with a different payload (SQL error 53002).</summary>
public sealed class IdempotencyConflictException(Exception? inner = null) : BookerException("Sms.IdempotencyConflict", inner);
