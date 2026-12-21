using Booker.Domain.Booking;

namespace Booker.Application.Booking;

// ---------------------------------------------------------------- Recurrence

/// <summary>How a new series repeats. Count or end date bound it; without either it stops at the business's maximum.</summary>
public sealed record RecurrenceRequest(
    RecurrenceFrequency Frequency,
    int Interval = 1,
    int? WeekdayMask = null,
    int? DayOfMonth = null,
    DateOnly? EndLocalDate = null,
    int? Count = null,
    int? SchedulePeriodId = null);

public sealed record RecurrenceRule(
    long RecurrenceRuleId,
    RecurrencePattern Pattern,
    string TimeZoneId,
    int? SchedulePeriodId,
    int HorizonWeeks,
    DateOnly MaterialisedUntil,
    long TemplateAppointmentId,
    long? ParentRecurrenceRuleId,
    bool IsActive);

/// <summary>A date of a series with no appointment: Skipped or Cancelled on purpose, or Conflict when it could not be booked.</summary>
public sealed record RecurrenceExceptionRecord(DateOnly Date, string Kind, string? ReasonCode);

public sealed record RecurrenceOccurrence(long AppointmentId, DateOnly OccurrenceDate, DateTime StartUtc, string StatusCode);

public sealed record RecurrenceSeries(
    RecurrenceRule Rule, IReadOnlyList<RecurrenceOccurrence> Occurrences, IReadOnlyList<RecurrenceExceptionRecord> Exceptions);

/// <summary>A series whose next occurrences are due to be created.</summary>
public sealed record DueRecurrenceRule(int TenantId, long RecurrenceRuleId);

/// <summary>What creating or extending a series did: the appointments made and the dates that could not be booked.</summary>
public sealed record RecurrenceResult(long RecurrenceRuleId, IReadOnlyList<RecurrenceOccurrence> Created, IReadOnlyList<RecurrenceExceptionRecord> Conflicts);

public interface IRecurrenceRepository
{
    Task<long> CreateRuleAsync(
        int tenantId, long? actorUserId, RecurrencePattern pattern, string timeZoneId, int? schedulePeriodId, int horizonWeeks,
        long templateAppointmentId, long? parentRecurrenceRuleId, CancellationToken cancellationToken = default);

    /// <summary>Makes an appointment the occurrence of a series on a local date (unique per series and date).</summary>
    Task AttachAsync(int tenantId, long recurrenceRuleId, long appointmentId, DateOnly occurrenceDate, CancellationToken cancellationToken = default);

    Task<RecurrenceSeries?> GetAsync(int tenantId, long recurrenceRuleId, CancellationToken cancellationToken = default);

    /// <summary>Records (or replaces) the exception for a date; a null kind removes it.</summary>
    Task SetExceptionAsync(int tenantId, long? actorUserId, long recurrenceRuleId, DateOnly occurrenceDate, string? kind, string? reasonCode, CancellationToken cancellationToken = default);

    Task SetMaterialisedAsync(int tenantId, long recurrenceRuleId, DateOnly until, bool complete, CancellationToken cancellationToken = default);

    /// <summary>Ends a series after <paramref name="lastDate"/> (null = before it started: the series is switched off).</summary>
    Task EndAsync(int tenantId, long? actorUserId, long recurrenceRuleId, DateOnly? lastDate, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DueRecurrenceRule>> ListDueAsync(DateOnly todayUtc, int maxRows, CancellationToken cancellationToken = default);
}

// ---------------------------------------------------------------- Waiting lists

public static class WaitingListStatus
{
    public const string Waiting = "Waiting";
    public const string Offered = "Offered";
    public const string Accepted = "Accepted";
    public const string Declined = "Declined";
    public const string Expired = "Expired";
    public const string Removed = "Removed";
}

/// <summary>
/// A customer waiting either for places on one session (<see cref="AppointmentId"/>) or for a service within an
/// optional time window (<see cref="ServiceId"/>).
/// </summary>
public sealed record WaitingListRequest(
    long CustomerId, long? AppointmentId = null, int? ServiceId = null, int Places = 1, DateTime? PreferredFromUtc = null,
    DateTime? PreferredToUtc = null, string? Notes = null);

public sealed record WaitingListEntry(
    long WaitingListEntryId,
    long? AppointmentId,
    int? ServiceId,
    string? ServiceName,
    long CustomerId,
    string CustomerName,
    int Places,
    DateTime? PreferredFromUtc,
    DateTime? PreferredToUtc,
    string Status,
    string? Notes,
    DateTime CreatedUtc,
    DateTime? OfferedUtc,
    DateTime? OfferExpiresUtc,
    long? OfferedAppointmentId,
    DateTime? OfferedStartUtc,
    long? ResultAppointmentId,
    byte[] RowVersion);

/// <summary>An appointment whose offers ran out, so its places or time can be offered to the next customer.</summary>
public sealed record ExpiredOffer(int TenantId, long AppointmentId);

public interface IWaitingListRepository
{
    Task<long> AddAsync(int tenantId, long? actorUserId, WaitingListRequest request, CancellationToken cancellationToken = default);

    Task<WaitingListEntry?> GetAsync(int tenantId, long waitingListEntryId, CancellationToken cancellationToken = default);

    /// <summary>Open entries (waiting or offered), optionally only those for one session.</summary>
    Task<IReadOnlyList<WaitingListEntry>> ListOpenAsync(int tenantId, long? appointmentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Offers freed places or time on an appointment to the customers waiting for it, in the order they joined
    /// (or to one entry only). Returns the entries offered.
    /// </summary>
    Task<IReadOnlyList<long>> OfferAsync(int tenantId, long appointmentId, int offerMinutes, long? onlyEntryId, CancellationToken cancellationToken = default);

    /// <summary>Closes an entry (Accepted, Declined, Removed) when it is in the expected status.</summary>
    Task CloseAsync(
        int tenantId, long? actorUserId, long waitingListEntryId, string expectedStatus, string status, long? resultAppointmentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ExpiredOffer>> ExpireOffersAsync(int maxRows, CancellationToken cancellationToken = default);
}

// ---------------------------------------------------------------- Session packages

public sealed record CustomerPackage(
    long CustomerPackageId,
    long CustomerId,
    int ServicePackageId,
    int ServiceId,
    string Name,
    int SessionsTotal,
    int SessionsUsed,
    decimal PriceAmount,
    string CurrencyCode,
    DateTime PurchasedUtc,
    DateTime? ExpiresUtc,
    DateTime? CancelledUtc)
{
    public int SessionsLeft => SessionsTotal - SessionsUsed;

    public bool IsUsable(DateTime nowUtc) => CancelledUtc is null && (ExpiresUtc is null || ExpiresUtc > nowUtc) && SessionsLeft > 0;
}

public interface ICustomerPackageRepository
{
    Task<long> SellAsync(int tenantId, long? actorUserId, long customerId, int servicePackageId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomerPackage>> ListForCustomerAsync(int tenantId, long customerId, CancellationToken cancellationToken = default);

    /// <summary>Uses sessions from a package for an attendee's places. Locks the package, so the balance never goes below zero.</summary>
    Task RedeemAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, long customerPackageId, CancellationToken cancellationToken = default);

    /// <summary>Gives back the sessions used for an appointment's attendees (or one attendee). Returns how many were given back.</summary>
    Task<int> ReturnAsync(int tenantId, long appointmentId, long? appointmentAttendeeId, CancellationToken cancellationToken = default);
}

// ---------------------------------------------------------------- Linked appointments and attendance

public sealed record AppointmentLink(long AppointmentLinkId, long FromAppointmentId, long ToAppointmentId, string LinkKind, DateTime ToStartUtc, string ToStatusCode);

public interface IAppointmentLinkRepository
{
    Task<long> AddAsync(int tenantId, long? actorUserId, long fromAppointmentId, long toAppointmentId, string linkKind, CancellationToken cancellationToken = default);

    /// <summary>Links from and to an appointment.</summary>
    Task<IReadOnlyList<AppointmentLink>> ListAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default);
}

public interface IAttendanceRepository
{
    Task SetAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, string? attendanceStatus, CancellationToken cancellationToken = default);
}

/// <summary>Where an appointment sits in a series (the extra details of an appointment that Phase 6 added).</summary>
public sealed record AppointmentSeriesInfo(long? RecurrenceRuleId, DateOnly? OccurrenceLocalDate);
