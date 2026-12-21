using Booker.Application.Management;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class LocationRepository(IDatabaseExecutor db) : ILocationRepository
{
    private static Location Map(DbRecord r) => new(
        r.GetInt32("LocationId"), r.GetGuid("PublicId"), r.GetString("Name"), r.GetString("TimeZoneId"), r.GetNullableString("Phone"),
        r.GetBoolean("IsActive"), r.GetInt16("SortOrder"), Address(r), r.GetBytes("RowVersion"));

    public Task<IReadOnlyList<Location>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Location.List, Map,
            new ParameterBuilder().Int("@TenantId", tenantId).Bit("@IncludeInactive", includeInactive), cancellationToken);

    public Task<LocationDetails?> GetAsync(int tenantId, int locationId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Location.Get, async (reader, ct) =>
        {
            var location = await reader.ReadSingleOrDefaultAsync(Map, ct).ConfigureAwait(false);
            var hours = await reader.ReadAsync(Interval, ct).ConfigureAwait(false);
            var closures = await reader.ReadAsync(r => new LocationClosure(
                r.GetInt64("LocationClosureId"), r.GetDateOnly("StartDate"), r.GetDateOnly("EndDate"), r.GetNullableString("Reason")), ct).ConfigureAwait(false);
            return location is null ? null : new LocationDetails(location, hours, closures);
        }, new ParameterBuilder().Int("@TenantId", tenantId).Int("@LocationId", locationId), cancellationToken);

    public async Task<int> CreateAsync(Actor actor, LocationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = ManagementMapping.Actor(actor)
            .NVarChar("@Name", input.Name.Trim(), 200)
            .VarChar("@TimeZoneId", input.TimeZoneId, 64)
            .NVarChar("@Phone", Clean(input.Phone), 40)
            .SmallInt("@SortOrder", checked((short)input.SortOrder))
            .AddressParameters(input.Address)
            .OutputInt("@LocationId");
        await db.ExecuteNonQueryAsync(KbProcedures.Location.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@LocationId");
    }

    public async Task<byte[]> UpdateAsync(Actor actor, int locationId, byte[] expectedRowVersion, LocationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = ManagementMapping.Actor(actor)
            .Int("@LocationId", locationId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@Name", input.Name.Trim(), 200)
            .VarChar("@TimeZoneId", input.TimeZoneId, 64)
            .NVarChar("@Phone", Clean(input.Phone), 40)
            .SmallInt("@SortOrder", checked((short)input.SortOrder))
            .Bit("@IsActive", input.IsActive)
            .AddressParameters(input.Address);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Location.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return RowVersionOrThrow(rowVersion, KbProcedures.Location.Update);
    }

    public Task ReplaceOpeningHoursAsync(Actor actor, int locationId, IReadOnlyCollection<WeeklyInterval> hours, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.LocationWorkingHours.Replace,
            ManagementMapping.Actor(actor).Int("@LocationId", locationId).WeeklyIntervals("@Intervals", hours), cancellationToken);

    public async Task<long> AddClosureAsync(Actor actor, int locationId, DateOnly startDate, DateOnly endDate, string? reason, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .Int("@LocationId", locationId)
            .Date("@StartDate", startDate)
            .Date("@EndDate", endDate)
            .NVarChar("@Reason", Clean(reason), 200)
            .OutputBigInt("@LocationClosureId");
        await db.ExecuteNonQueryAsync(KbProcedures.LocationClosure.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@LocationClosureId");
    }

    public Task RemoveClosureAsync(Actor actor, long locationClosureId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.LocationClosure.Remove,
            ManagementMapping.Actor(actor).BigInt("@LocationClosureId", locationClosureId), cancellationToken);
}
