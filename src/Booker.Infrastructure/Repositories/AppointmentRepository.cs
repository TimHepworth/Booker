using Booker.Application.Booking;
using Booker.Domain.Booking;
using Booker.Domain.Configuration;
using Booker.Domain.Exceptions;
using Booker.Infrastructure.Data;
using Microsoft.Extensions.Caching.Memory;

namespace Booker.Infrastructure.Repositories;

public sealed class AppointmentRepository(IDatabaseExecutor db) : IAppointmentRepository
{
    public async Task<BookingResult> CreateAsync(BookingRequest request, AppointmentPlan plan, bool allowStaffOverlap, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(plan);
        var p = new ParameterBuilder()
            .Int("@TenantId", request.TenantId)
            .BigInt("@ActorUserId", request.ActorUserId)
            .VarChar("@Source", request.Source.ToString(), 10)
            .VarChar("@StatusCode", plan.StatusCode, 20)
            .VarChar("@SubStatusCode", request.SubStatusCode, 50)
            .DateTime2("@HoldExpiresUtc", plan.HoldExpiresUtc)
            .Char("@CurrencyCode", plan.CurrencyCode, 3)
            .Attendees("@Attendees", request.Attendees);
        Common(p, request, plan, allowStaffOverlap);

        var row = await db.QuerySingleAsync(KbProcedures.Appointment.Create,
            r => (Id: r.GetInt64("AppointmentId"), PublicId: r.GetGuid("PublicId"), Reference: r.GetString("BookingReference"), RowVersion: r.GetBytes("RowVersion")),
            p, cancellationToken).ConfigureAwait(false);
        return new BookingResult(row.Id, row.PublicId, row.Reference, row.RowVersion, plan);
    }

    public async Task<byte[]> UpdateAsync(
        BookingRequest request, long appointmentId, byte[] expectedRowVersion, AppointmentPlan plan, bool replaceAttendees, bool allowStaffOverlap,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(plan);
        var p = new ParameterBuilder()
            .Int("@TenantId", request.TenantId)
            .BigInt("@ActorUserId", request.ActorUserId)
            .BigInt("@AppointmentId", appointmentId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .Attendees("@Attendees", replaceAttendees ? request.Attendees : [])
            .Bit("@ReplaceAttendees", replaceAttendees);
        Common(p, request, plan, allowStaffOverlap);

        var rowVersion = await db.QuerySingleAsync(KbProcedures.Appointment.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return ManagementMapping.RowVersionOrThrow(rowVersion, KbProcedures.Appointment.Update);
    }

    private static void Common(ParameterBuilder p, BookingRequest request, AppointmentPlan plan, bool allowStaffOverlap) => p
        .Int("@LocationId", plan.LocationId)
        .BigInt("@AddressId", plan.AddressId)
        .DateTime2("@StartUtc", plan.StartUtc)
        .DateTime2("@EndUtc", plan.EndUtc)
        .VarChar("@TimeZoneId", plan.TimeZoneId, 64)
        .SmallInt("@Capacity", checked((short)plan.Capacity))
        .Decimal("@PriceAmount", plan.PriceAmount)
        .Decimal("@DepositAmount", plan.DepositAmount)
        .NVarChar("@Title", ManagementMapping.Clean(request.Title), 200)
        .NVarChar("@InternalNotes", ManagementMapping.Clean(request.InternalNotes), 2000)
        .AppointmentServices("@Services", plan.Services)
        .Allocations("@Staff", plan.Staff)
        .Allocations("@Resources", plan.Resources)
        .Bit("@AllowStaffOverlap", allowStaffOverlap);

    public async Task<byte[]> ChangeStatusAsync(
        int tenantId, long? actorUserId, long appointmentId, byte[]? expectedRowVersion, string toStatus, string? subStatus, string? reason,
        CancellationToken cancellationToken = default)
    {
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .BigInt("@AppointmentId", appointmentId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .VarChar("@ToStatusCode", toStatus, 20)
            .VarChar("@SubStatusCode", subStatus, 50)
            .NVarChar("@Reason", ManagementMapping.Clean(reason), 500);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Appointment.ChangeStatus, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return ManagementMapping.RowVersionOrThrow(rowVersion, KbProcedures.Appointment.ChangeStatus);
    }

    public Task<AppointmentDetails?> GetAsync(int tenantId, long appointmentId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Appointment.Get, async (reader, ct) =>
        {
            var appointment = await reader.ReadSingleOrDefaultAsync(r => new Appointment(
                r.GetInt64("AppointmentId"), r.GetGuid("PublicId"), r.GetString("BookingReference"), r.GetNullableInt32("LocationId"),
                r.GetNullableInt64("AddressId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"), r.GetString("TimeZoneId"),
                r.GetString("StatusCode"), r.GetNullableString("SubStatusCode"), r.GetInt16("Capacity"), r.GetNullableDecimal("PriceAmount"),
                r.GetString("CurrencyCode"), r.GetDecimal("DepositAmount"), r.GetNullableUtcDateTime("HoldExpiresUtc"),
                r.GetEnum<BookingSource>("Source"), r.GetNullableString("Title"), r.GetNullableString("InternalNotes"), r.GetUtcDateTime("CreatedUtc"),
                r.GetNullableInt64("CreatedByUserId"), r.GetBytes("RowVersion"))
            {
                RecurrenceRuleId = r.GetNullableInt64("RecurrenceRuleId"),
                OccurrenceLocalDate = r.GetNullableDateOnly("OccurrenceLocalDate"),
            }, ct).ConfigureAwait(false);
            var services = await reader.ReadAsync(r => new PlannedService(
                r.GetByte("SequenceNo"), r.GetInt32("ServiceId"), r.GetString("ServiceName"), r.GetInt16("StartOffsetMinutes"), r.GetInt16("DurationMinutes"),
                r.GetInt16("PreparationMinutes"), r.GetInt16("CleanupMinutes"), r.GetEnum<PricingMode>("PricingMode"), r.GetNullableDecimal("PriceAmount")), ct)
                .ConfigureAwait(false);
            var staff = await reader.ReadAsync(Allocation, ct).ConfigureAwait(false);
            var resources = await reader.ReadAsync(Allocation, ct).ConfigureAwait(false);
            var attendees = await reader.ReadAsync(r => new AppointmentAttendeeRecord(
                r.GetInt64("AppointmentAttendeeId"), r.GetInt64("CustomerId"), r.GetString("CustomerName"), r.GetNullableInt64("ServiceRecipientId"),
                r.GetBoolean("IsPrimary"), r.GetInt16("Places"), r.GetNullableString("AttendanceStatus"), r.GetUtcDateTime("BookedUtc"),
                r.GetNullableUtcDateTime("CancelledUtc"))
            {
                CustomerPackageId = r.GetNullableInt64("CustomerPackageId"),
            }, ct).ConfigureAwait(false);
            var history = await reader.ReadAsync(r => new AppointmentStatusChange(
                r.GetNullableString("FromStatusCode"), r.GetString("ToStatusCode"), r.GetNullableString("SubStatusCode"), r.GetNullableString("Reason"),
                r.GetUtcDateTime("ChangedUtc"), r.GetNullableInt64("ChangedByUserId")), ct).ConfigureAwait(false);
            return appointment is null ? null : new AppointmentDetails(appointment, services, staff, resources, attendees, history);
        }, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AppointmentId", appointmentId), cancellationToken);

    private static AppointmentAllocation Allocation(DbRecord r) => new(
        r.GetInt32("OwnerId"), r.GetString("OwnerName"), r.GetByte("SequenceNo"), r.GetInt16("Quantity"),
        new TimeRange(r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc")),
        new TimeRange(r.GetUtcDateTime("BlockStartUtc"), r.GetUtcDateTime("BlockEndUtc")), r.GetBoolean("IsActive"));

    public async Task<long> AddAttendeeAsync(int tenantId, long? actorUserId, long appointmentId, BookingAttendee attendee, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attendee);
        var p = new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .BigInt("@ActorUserId", actorUserId)
            .BigInt("@AppointmentId", appointmentId)
            .BigInt("@CustomerId", attendee.CustomerId)
            .BigInt("@ServiceRecipientId", attendee.ServiceRecipientId)
            .SmallInt("@Places", checked((short)attendee.Places));
        var id = await db.QuerySingleAsync(KbProcedures.AppointmentAttendee.Add, r => r.GetInt64("AppointmentAttendeeId"), p, cancellationToken).ConfigureAwait(false);
        return id;
    }

    public async Task<RemovedAttendee> RemoveAttendeeAsync(int tenantId, long? actorUserId, long appointmentAttendeeId, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.AppointmentAttendee.Remove,
            r => new RemovedAttendee(r.GetInt64("AppointmentId"), r.GetUtcDateTime("StartUtc"), r.GetString("StatusCode"), r.GetBytes("RowVersion")),
            new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@ActorUserId", actorUserId).BigInt("@AppointmentAttendeeId", appointmentAttendeeId),
            cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();

    public Task<IReadOnlyList<BookingConflict>> CheckConflictsAsync(
        int tenantId, long? excludeAppointmentId, IReadOnlyList<PlannedAllocation> staff, IReadOnlyList<PlannedAllocation> resources,
        bool allowStaffOverlap, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Appointment.CheckConflicts,
            r => new BookingConflict(r.GetString("OwnerKind"), r.GetInt32("OwnerId"), r.GetInt32("ErrorNumber") == 51002),
            new ParameterBuilder()
                .Int("@TenantId", tenantId)
                .BigInt("@ExcludeAppointmentId", excludeAppointmentId)
                .Allocations("@Staff", staff)
                .Allocations("@Resources", resources)
                .Bit("@AllowStaffOverlap", allowStaffOverlap)
                .Bit("@Raise", false),
            cancellationToken);

    public async Task<int> ReleaseExpiredHoldsAsync(int batchSize = 100, CancellationToken cancellationToken = default) =>
        await db.QuerySingleAsync(KbProcedures.Appointment.ReleaseExpiredHolds, r => r.GetInt32("Released"),
            new ParameterBuilder().Int("@BatchSize", batchSize), cancellationToken).ConfigureAwait(false);

    public Task<IReadOnlyList<OutboxEvent>> ListPendingOutboxAsync(long afterOutboxEventId, int maxRows, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.OutboxEvent.ListPending,
            r => new OutboxEvent(r.GetInt64("OutboxEventId"), r.GetInt32("TenantId"), r.GetString("EventType"), r.GetString("AggregateType"),
                r.GetInt64("AggregateId"), r.GetNullableString("PayloadJson"), r.GetUtcDateTime("CreatedUtc")),
            new ParameterBuilder().BigInt("@AfterOutboxEventId", afterOutboxEventId).Int("@MaxRows", maxRows), cancellationToken);
}

public sealed class AvailabilityRepository(IDatabaseExecutor db) : IAvailabilityRepository
{
    public Task<AvailabilityContext> GetContextAsync(
        int tenantId, TimeRange range, IReadOnlyCollection<int> staffIds, IReadOnlyCollection<int> resourceIds, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Availability.GetContext, async (reader, ct) =>
        {
            var staff = await reader.ReadAsync(r => (Id: r.GetInt32("StaffId"), Name: r.GetString("DisplayName"), Bookable: r.GetBoolean("IsBookable"),
                Active: r.GetBoolean("IsActive"), Sort: (int)r.GetInt16("SortOrder")), ct).ConfigureAwait(false);
            var staffWeek = await reader.ReadAsync(r => (Id: r.GetInt32("StaffId"), Interval: ManagementMapping.Interval(r)), ct).ConfigureAwait(false);
            var staffLocations = await reader.ReadAsync(r => (Id: r.GetInt32("StaffId"), LocationId: r.GetInt32("LocationId")), ct).ConfigureAwait(false);
            var timeOff = await reader.ReadAsync(r => (Id: r.GetInt32("StaffId"), Range: Range(r, "StartUtc", "EndUtc")), ct).ConfigureAwait(false);
            var resources = await reader.ReadAsync(r => new ResourceCalendar(r.GetInt32("ResourceId"), r.GetString("Name"), r.GetInt32("ResourceTypeId"),
                r.GetNullableInt32("LocationId"), r.GetInt16("Capacity"), r.GetBoolean("IsPooled"), r.GetBoolean("IsBookable"), r.GetBoolean("IsActive"),
                r.GetInt16("SortOrder"), [], []), ct).ConfigureAwait(false);
            var resourceWeek = await reader.ReadAsync(r => (Id: r.GetInt32("ResourceId"), Interval: ManagementMapping.Interval(r)), ct).ConfigureAwait(false);
            var closures = await reader.ReadAsync(r => (Id: r.GetInt32("ResourceId"), Range: Range(r, "StartUtc", "EndUtc")), ct).ConfigureAwait(false);
            var locations = await reader.ReadAsync(r => (Id: r.GetInt32("LocationId"), Zone: r.GetString("TimeZoneId"), Active: r.GetBoolean("IsActive")), ct)
                .ConfigureAwait(false);
            var locationWeek = await reader.ReadAsync(r => (Id: r.GetInt32("LocationId"), Interval: ManagementMapping.Interval(r)), ct).ConfigureAwait(false);
            var locationClosures = await reader.ReadAsync(r => (Id: r.GetInt32("LocationId"), Start: r.GetDateOnly("StartDate"), End: r.GetDateOnly("EndDate")), ct)
                .ConfigureAwait(false);
            var staffHeld = await reader.ReadAsync(Held, ct).ConfigureAwait(false);
            var resourceHeld = await reader.ReadAsync(Held, ct).ConfigureAwait(false);

            var staffWeekById = staffWeek.ToLookup(w => w.Id, w => w.Interval);
            var staffLocationsById = staffLocations.ToLookup(l => l.Id, l => l.LocationId);
            var timeOffById = timeOff.ToLookup(t => t.Id, t => t.Range);
            var resourceWeekById = resourceWeek.ToLookup(w => w.Id, w => w.Interval);
            var closuresById = closures.ToLookup(c => c.Id, c => c.Range);
            var locationWeekById = locationWeek.ToLookup(w => w.Id, w => w.Interval);
            var locationClosuresById = locationClosures.ToLookup(c => c.Id, c => (c.Start, c.End));

            return new AvailabilityContext(
                staff.ToDictionary(s => s.Id, s => new StaffCalendar(s.Id, s.Name, s.Bookable, s.Active, s.Sort,
                    [.. staffWeekById[s.Id]], [.. staffLocationsById[s.Id]], [.. timeOffById[s.Id]])),
                resources.ToDictionary(r => r.ResourceId, r => r with { Week = [.. resourceWeekById[r.ResourceId]], Closures = [.. closuresById[r.ResourceId]] }),
                locations.ToDictionary(l => l.Id, l => new LocationCalendar(l.Id, l.Zone, l.Active, [.. locationWeekById[l.Id]], [.. locationClosuresById[l.Id]])),
                staffHeld,
                resourceHeld);
        }, new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .DateTime2("@FromUtc", range.Start)
            .DateTime2("@ToUtc", range.End)
            .IdList("@StaffIds", staffIds.Select(i => (long)i))
            .IdList("@ResourceIds", resourceIds.Select(i => (long)i)), cancellationToken);

    private static TimeRange Range(DbRecord r, string start, string end) => new(r.GetUtcDateTime(start), r.GetUtcDateTime(end));

    private static HeldAllocation Held(DbRecord r) =>
        new(r.GetInt32("OwnerId"), r.GetInt64("AppointmentId"), r.GetInt16("Quantity"), Range(r, "BlockStartUtc", "BlockEndUtc"));
}

/// <summary>Statuses are platform data that change only with a release, so they are cached for the process.</summary>
public sealed class AppointmentStatusRepository(IDatabaseExecutor db, IMemoryCache cache) : IAppointmentStatusRepository
{
    private const string CacheKey = "kb:appointment-statuses";

    public async Task<AppointmentStatusCatalogue> GetCatalogueAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(CacheKey, out AppointmentStatusCatalogue? cached) && cached is not null)
        {
            return cached;
        }

        var catalogue = await db.QueryMultipleAsync(KbProcedures.AppointmentStatus.List, async (reader, ct) =>
        {
            var statuses = await reader.ReadAsync(r => new AppointmentStatusBehaviour(r.GetString("StatusCode"), r.GetBoolean("BlocksCapacity"),
                r.GetBoolean("IsTerminal"), r.GetBoolean("IsCancellation"), r.GetBoolean("CountsAsAttended"), r.GetInt16("SortOrder")), ct).ConfigureAwait(false);
            var transitions = await reader.ReadAsync(r => (r.GetString("FromStatusCode"), r.GetString("ToStatusCode")), ct).ConfigureAwait(false);
            return new AppointmentStatusCatalogue(statuses, transitions);
        }, null, cancellationToken).ConfigureAwait(false);
        cache.Set(CacheKey, catalogue, TimeSpan.FromHours(1));
        return catalogue;
    }
}
