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
