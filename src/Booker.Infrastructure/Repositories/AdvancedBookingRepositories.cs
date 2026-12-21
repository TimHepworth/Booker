using Booker.Application.Booking;
using Booker.Domain.Booking;
using Booker.Domain.Exceptions;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class RecurrenceRepository(IDatabaseExecutor db) : IRecurrenceRepository
{
    public async Task<long> CreateRuleAsync(
        int tenantId, long? actorUserId, RecurrencePattern pattern, string timeZoneId, int? schedulePeriodId, int horizonWeeks,
        long templateAppointmentId, long? parentRecurrenceRuleId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .VarChar("@Frequency", pattern.Frequency.ToString(), 12)
            .SmallInt("@Interval", checked((short)pattern.Interval))
            .TinyInt("@WeekdayMask", pattern.WeekdayMask is { } mask ? checked((byte)mask) : null)
            .TinyInt("@DayOfMonth", pattern.DayOfMonth is { } day ? checked((byte)day) : null)
            .Date("@StartLocalDate", pattern.StartDate)
            .Time("@StartLocalTime", pattern.StartTime)
            .VarChar("@TimeZoneId", timeZoneId, 64)
            .Date("@EndLocalDate", pattern.EndDate)
            .SmallInt("@OccurrenceCount", checked((short)pattern.Count))
            .Int("@SchedulePeriodId", schedulePeriodId)
            .SmallInt("@HorizonWeeks", checked((short)horizonWeeks))
            .BigInt("@TemplateAppointmentId", templateAppointmentId)
            .BigInt("@ParentRecurrenceRuleId", parentRecurrenceRuleId)
            .OutputBigInt("@RecurrenceRuleId");
        await db.ExecuteNonQueryAsync(KbProcedures.RecurrenceRule.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@RecurrenceRuleId");
    }

    public Task AttachAsync(int tenantId, long recurrenceRuleId, long appointmentId, DateOnly occurrenceDate, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.RecurrenceRule.Attach,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@RecurrenceRuleId", recurrenceRuleId).BigInt("@AppointmentId", appointmentId)
                .Date("@OccurrenceLocalDate", occurrenceDate),
            cancellationToken);

    public Task<RecurrenceSeries?> GetAsync(int tenantId, long recurrenceRuleId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.RecurrenceRule.Get, async (reader, ct) =>
        {
            var rule = await reader.ReadSingleOrDefaultAsync(r => new RecurrenceRule(
                r.GetInt64("RecurrenceRuleId"),
                new RecurrencePattern(
                    r.GetEnum<RecurrenceFrequency>("Frequency"), r.GetInt16("Interval"),
                    r.GetDateOnly("StartLocalDate"), r.GetTimeOnly("StartLocalTime"),
                    r.IsNull("WeekdayMask") ? null : r.GetByte("WeekdayMask"),
                    r.IsNull("DayOfMonth") ? null : r.GetByte("DayOfMonth"),
                    r.GetNullableDateOnly("EndLocalDate"), r.GetInt16("OccurrenceCount")),
                r.GetString("TimeZoneId"), r.GetNullableInt32("SchedulePeriodId"), r.GetInt16("HorizonWeeks"), r.GetDateOnly("MaterialisedUntilLocalDate"),
                r.GetInt64("TemplateAppointmentId"), r.GetNullableInt64("ParentRecurrenceRuleId"), r.GetBoolean("IsActive")), ct).ConfigureAwait(false);
            var occurrences = await reader.ReadAsync(r => new RecurrenceOccurrence(
                r.GetInt64("AppointmentId"), r.GetDateOnly("OccurrenceLocalDate"), r.GetUtcDateTime("StartUtc"), r.GetString("StatusCode")), ct).ConfigureAwait(false);
            var exceptions = await reader.ReadAsync(r => new RecurrenceExceptionRecord(
                r.GetDateOnly("OriginalLocalDate"), r.GetString("Kind"), r.GetNullableString("ReasonCode")), ct).ConfigureAwait(false);
            return rule is null ? null : new RecurrenceSeries(rule, occurrences, exceptions);
        }, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@RecurrenceRuleId", recurrenceRuleId), cancellationToken);

    public Task SetExceptionAsync(
        int tenantId, long? actorUserId, long recurrenceRuleId, DateOnly occurrenceDate, string? kind, string? reasonCode, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.RecurrenceExceptionDate.Set,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@RecurrenceRuleId", recurrenceRuleId)
                .Date("@OriginalLocalDate", occurrenceDate).VarChar("@Kind", kind, 10).VarChar("@ReasonCode", reasonCode, 100),
            cancellationToken);

    public Task SetMaterialisedAsync(int tenantId, long recurrenceRuleId, DateOnly until, bool complete, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.RecurrenceRule.SetMaterialised,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@RecurrenceRuleId", recurrenceRuleId).Date("@UntilLocalDate", until).Bit("@Complete", complete),
            cancellationToken);

    public Task EndAsync(int tenantId, long? actorUserId, long recurrenceRuleId, DateOnly? lastDate, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.RecurrenceRule.End,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@RecurrenceRuleId", recurrenceRuleId)
                .Date("@LastLocalDate", lastDate),
            cancellationToken);

    public Task<IReadOnlyList<DueRecurrenceRule>> ListDueAsync(DateOnly todayUtc, int maxRows, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.RecurrenceRule.ListDue, r => new DueRecurrenceRule(r.GetInt32("TenantId"), r.GetInt64("RecurrenceRuleId")),
            new ParameterBuilder().Date("@TodayUtc", todayUtc).Int("@MaxRows", maxRows), cancellationToken);
}

public sealed class WaitingListRepository(IDatabaseExecutor db) : IWaitingListRepository
{
    private static WaitingListEntry Map(DbRecord r) => new(
        r.GetInt64("WaitingListEntryId"), r.GetNullableInt64("AppointmentId"), r.GetNullableInt32("ServiceId"), r.GetNullableString("ServiceName"),
        r.GetInt64("CustomerId"), r.GetString("CustomerName"), r.GetInt16("Places"), r.GetNullableUtcDateTime("PreferredFromUtc"),
        r.GetNullableUtcDateTime("PreferredToUtc"), r.GetString("Status"), r.GetNullableString("Notes"), r.GetUtcDateTime("CreatedUtc"),
        r.GetNullableUtcDateTime("OfferedUtc"), r.GetNullableUtcDateTime("OfferExpiresUtc"), r.GetNullableInt64("OfferedAppointmentId"),
        r.GetNullableUtcDateTime("OfferedStartUtc"), r.GetNullableInt64("ResultAppointmentId"), r.GetBytes("RowVersion"));

    public async Task<long> AddAsync(int tenantId, long? actorUserId, WaitingListRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .BigInt("@CustomerId", request.CustomerId)
            .BigInt("@AppointmentId", request.AppointmentId)
            .Int("@ServiceId", request.ServiceId)
            .SmallInt("@Places", checked((short)request.Places))
            .DateTime2("@PreferredFromUtc", request.PreferredFromUtc)
            .DateTime2("@PreferredToUtc", request.PreferredToUtc)
            .NVarChar("@Notes", Clean(request.Notes), 500)
            .OutputBigInt("@WaitingListEntryId");
        await db.ExecuteNonQueryAsync(KbProcedures.WaitingList.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@WaitingListEntryId");
    }

    public Task<WaitingListEntry?> GetAsync(int tenantId, long waitingListEntryId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.WaitingList.Get, Map,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@WaitingListEntryId", waitingListEntryId), cancellationToken);

    public Task<IReadOnlyList<WaitingListEntry>> ListOpenAsync(int tenantId, long? appointmentId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.WaitingList.ListOpen, Map,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentId", appointmentId), cancellationToken);

    public Task<IReadOnlyList<long>> OfferAsync(int tenantId, long appointmentId, int offerMinutes, long? onlyEntryId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.WaitingList.Offer, r => r.GetInt64("WaitingListEntryId"),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentId", appointmentId).Int("@OfferMinutes", offerMinutes)
                .BigInt("@OnlyEntryId", onlyEntryId),
            cancellationToken);

    public Task CloseAsync(
        int tenantId, long? actorUserId, long waitingListEntryId, string expectedStatus, string status, long? resultAppointmentId,
        CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.WaitingList.Close,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@WaitingListEntryId", waitingListEntryId)
                .VarChar("@ExpectedStatus", expectedStatus, 10).VarChar("@Status", status, 10).BigInt("@ResultAppointmentId", resultAppointmentId),
            cancellationToken);

    public Task<IReadOnlyList<ExpiredOffer>> ExpireOffersAsync(int maxRows, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.WaitingList.ExpireOffers, r => new ExpiredOffer(r.GetInt32("TenantId"), r.GetInt64("AppointmentId")),
            new ParameterBuilder().Int("@MaxRows", maxRows), cancellationToken);
}

public sealed class CustomerPackageRepository(IDatabaseExecutor db) : ICustomerPackageRepository
{
    public async Task<long> SellAsync(int tenantId, long? actorUserId, long customerId, int servicePackageId, CancellationToken cancellationToken = default)
    {
        var p = new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@CustomerId", customerId)
            .Int("@ServicePackageId", servicePackageId).OutputBigInt("@CustomerPackageId");
        await db.ExecuteNonQueryAsync(KbProcedures.CustomerPackage.Sell, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@CustomerPackageId");
    }

    public Task<IReadOnlyList<CustomerPackage>> ListForCustomerAsync(int tenantId, long customerId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.CustomerPackage.ListForCustomer, r => new CustomerPackage(
                r.GetInt64("CustomerPackageId"), r.GetInt64("CustomerId"), r.GetInt32("ServicePackageId"), r.GetInt32("ServiceId"), r.GetString("Name"),
                r.GetInt16("SessionsTotal"), r.GetInt16("SessionsUsed"), r.GetDecimal("PriceAmount"), r.GetString("CurrencyCode"),
                r.GetUtcDateTime("PurchasedUtc"), r.GetNullableUtcDateTime("ExpiresUtc"), r.GetNullableUtcDateTime("CancelledUtc")),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@CustomerId", customerId), cancellationToken);

    public Task RedeemAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, long customerPackageId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.CustomerPackage.Redeem,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@AppointmentAttendeeId", appointmentAttendeeId)
                .BigInt("@CustomerPackageId", customerPackageId),
            cancellationToken);

    public async Task<int> ReturnAsync(int tenantId, long appointmentId, long? appointmentAttendeeId, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.CustomerPackage.Return, r => r.GetInt32("Returned"),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentId", appointmentId).BigInt("@AppointmentAttendeeId", appointmentAttendeeId),
            cancellationToken).ConfigureAwait(false);
}

public sealed class AppointmentLinkRepository(IDatabaseExecutor db) : IAppointmentLinkRepository, IAttendanceRepository
{
    public async Task<long> AddAsync(int tenantId, long? actorUserId, long fromAppointmentId, long toAppointmentId, string linkKind, CancellationToken cancellationToken = default)
    {
        var p = new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@FromAppointmentId", fromAppointmentId)
            .BigInt("@ToAppointmentId", toAppointmentId).VarChar("@LinkKind", linkKind, 12).OutputBigInt("@AppointmentLinkId");
        await db.ExecuteNonQueryAsync(KbProcedures.AppointmentLink.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@AppointmentLinkId");
    }

    public Task<IReadOnlyList<AppointmentLink>> ListAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.AppointmentLink.List, r => new AppointmentLink(
                r.GetInt64("AppointmentLinkId"), r.GetInt64("FromAppointmentId"), r.GetInt64("ToAppointmentId"), r.GetString("LinkKind"),
                r.GetUtcDateTime("ToStartUtc"), r.GetString("ToStatusCode")),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentId", appointmentId), cancellationToken);

    public Task SetAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, string? attendanceStatus, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.AppointmentAttendee.SetAttendance,
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@AppointmentAttendeeId", appointmentAttendeeId)
                .VarChar("@AttendanceStatus", attendanceStatus, 10),
            cancellationToken);
}
