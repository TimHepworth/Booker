using Booker.Application.Management;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class StaffRepository(IDatabaseExecutor db) : IStaffRepository
{
    private static StaffMember Map(DbRecord r) => new(
        r.GetInt32("StaffId"), r.GetGuid("PublicId"), r.GetNullableInt64("UserId"), r.GetString("DisplayName"),
        r.GetNullableString("Email"), r.GetNullableString("Phone"), r.GetString("ColourKey"), r.GetBoolean("IsBookable"),
        r.GetBoolean("IsActive"), r.GetInt16("SortOrder"), r.GetBytes("RowVersion"));

    public Task<IReadOnlyList<StaffMember>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Staff.List, Map,
            new ParameterBuilder().Int("@TenantId", tenantId).Bit("@IncludeInactive", includeInactive), cancellationToken);

    public Task<StaffDetails?> GetAsync(int tenantId, int staffId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Staff.Get, async (reader, ct) =>
        {
            var staff = await reader.ReadSingleOrDefaultAsync(Map, ct).ConfigureAwait(false);
            var availability = await reader.ReadAsync(Interval, ct).ConfigureAwait(false);
            var timeOff = await reader.ReadAsync(r => new StaffTimeOff(
                r.GetInt64("StaffTimeOffId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"),
                r.GetEnum<TimeOffKind>("Kind"), r.GetNullableString("Note")), ct).ConfigureAwait(false);
            var services = await reader.ReadAsync(Id32, ct).ConfigureAwait(false);
            var locations = await reader.ReadAsync(Id32, ct).ConfigureAwait(false);
            return staff is null ? null : new StaffDetails(staff, availability, timeOff, services, locations);
        }, new ParameterBuilder().Int("@TenantId", tenantId).Int("@StaffId", staffId), cancellationToken);

    public async Task<int> CreateAsync(Actor actor, StaffInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor), input).OutputInt("@StaffId");
        await db.ExecuteNonQueryAsync(KbProcedures.Staff.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@StaffId");
    }

    public async Task<byte[]> UpdateAsync(Actor actor, int staffId, byte[] expectedRowVersion, StaffInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor).Int("@StaffId", staffId).Binary("@ExpectedRowVersion", expectedRowVersion, 8), input)
            .Bit("@IsActive", input.IsActive);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Staff.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return RowVersionOrThrow(rowVersion, KbProcedures.Staff.Update);
    }

    private static ParameterBuilder Common(ParameterBuilder p, StaffInput input) => p
        .NVarChar("@DisplayName", input.DisplayName.Trim(), 200)
        .NVarChar("@Email", Clean(input.Email), 256)
        .NVarChar("@Phone", Clean(input.Phone), 40)
        .VarChar("@ColourKey", input.ColourKey, 20)
        .Bit("@IsBookable", input.IsBookable)
        .SmallInt("@SortOrder", checked((short)input.SortOrder))
        .BigInt("@UserId", input.UserId);

    public Task ReplaceAvailabilityAsync(Actor actor, int staffId, IReadOnlyCollection<WeeklyInterval> intervals, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StaffAvailability.Replace,
            ManagementMapping.Actor(actor).Int("@StaffId", staffId).Int("@LocationId", null).WeeklyIntervals("@Intervals", intervals), cancellationToken);

    public async Task<long> AddTimeOffAsync(Actor actor, int staffId, DateTime startUtc, DateTime endUtc, TimeOffKind kind, string? note, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .Int("@StaffId", staffId)
            .DateTime2("@StartUtc", startUtc)
            .DateTime2("@EndUtc", endUtc)
            .VarChar("@Kind", kind.ToString(), 10)
            .NVarChar("@Note", Clean(note), 200)
            .OutputBigInt("@StaffTimeOffId");
        await db.ExecuteNonQueryAsync(KbProcedures.StaffTimeOff.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@StaffTimeOffId");
    }

    public Task RemoveTimeOffAsync(Actor actor, long staffTimeOffId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StaffTimeOff.Remove,
            ManagementMapping.Actor(actor).BigInt("@StaffTimeOffId", staffTimeOffId), cancellationToken);

    public Task ReplaceServicesAsync(Actor actor, int staffId, IEnumerable<int> serviceIds, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StaffService.ReplaceForStaff,
            ManagementMapping.Actor(actor).Int("@StaffId", staffId).IdList("@ServiceIds", serviceIds.Select(i => (long)i)), cancellationToken);

    public Task ReplaceLocationsAsync(Actor actor, int staffId, IEnumerable<int> locationIds, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StaffLocation.Replace,
            ManagementMapping.Actor(actor).Int("@StaffId", staffId).IdList("@LocationIds", locationIds.Select(i => (long)i)), cancellationToken);
}
