using Booker.Application.Diary;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

/// <summary>The diary's visible range in one round trip (KB_SP_Appointment_ListForDiary).</summary>
public sealed class DiaryRepository(IDatabaseExecutor db) : IDiaryRepository
{
    public Task<DiaryRows> ListAsync(int tenantId, DateTime fromUtc, DateTime toUtc, int? locationId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Appointment.ListForDiary, async (reader, ct) =>
        {
            var appointments = await reader.ReadAsync(r => new DiaryRow(
                r.GetInt64("AppointmentId"), r.GetString("BookingReference"), r.GetNullableInt32("LocationId"),
                r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"), r.GetString("StatusCode"), r.GetNullableString("SubStatusCode"),
                r.GetInt16("Capacity"), r.GetInt32("PlacesTaken"), r.GetNullableDecimal("PriceAmount"), r.GetString("CurrencyCode"),
                r.GetNullableString("Title"), r.GetNullableString("CustomerName"), r.GetNullableInt32("ServiceId"), r.GetNullableString("ServiceName"),
                r.GetString("ColourKey"), r.GetInt32("ServiceCount"), r.GetBytes("RowVersion"))
            {
                Repeats = !r.IsNull("RecurrenceRuleId"),
            }, ct).ConfigureAwait(false);
            var staff = await reader.ReadAsync(Allocation, ct).ConfigureAwait(false);
            var resources = await reader.ReadAsync(Allocation, ct).ConfigureAwait(false);
            return new DiaryRows(appointments, staff, resources);
        }, new ParameterBuilder()
            .Int("@TenantId", tenantId)
            .DateTime2("@FromUtc", fromUtc)
            .DateTime2("@ToUtc", toUtc)
            .Int("@LocationId", locationId), cancellationToken);

    private static DiaryAllocationRow Allocation(DbRecord r) => new(
        r.GetInt64("AppointmentId"), r.GetInt32("OwnerId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"),
        r.GetUtcDateTime("BlockStartUtc"), r.GetUtcDateTime("BlockEndUtc"));
}
