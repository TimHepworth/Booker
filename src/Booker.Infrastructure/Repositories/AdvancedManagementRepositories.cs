using Booker.Application.Management;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class ServiceAreaRepository(IDatabaseExecutor db) : IServiceAreaRepository
{
    public Task<IReadOnlyList<ServiceArea>> ListAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.ServiceArea.List, async (reader, ct) =>
        {
            var areas = await reader.ReadAsync(r => (Id: r.GetInt32("ServiceAreaId"), Name: r.GetString("Name"), Travel: r.GetNullableInt16("TravelMinutes"),
                Active: r.GetBoolean("IsActive"), RowVersion: r.GetBytes("RowVersion")), ct).ConfigureAwait(false);
            var prefixes = await reader.ReadAsync(r => (Id: r.GetInt32("ServiceAreaId"), Prefix: r.GetString("Prefix")), ct).ConfigureAwait(false);
            var staff = await reader.ReadAsync(r => (Id: r.GetInt32("ServiceAreaId"), StaffId: r.GetInt32("StaffId")), ct).ConfigureAwait(false);
            return (IReadOnlyList<ServiceArea>)[.. areas.Select(a => new ServiceArea(a.Id, a.Name, a.Travel, a.Active,
                [.. prefixes.Where(p => p.Id == a.Id).Select(p => p.Prefix)], [.. staff.Where(s => s.Id == a.Id).Select(s => s.StaffId)], a.RowVersion))];
        }, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> SaveAsync(Actor actor, int? serviceAreaId, byte[]? expectedRowVersion, ServiceAreaInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = ManagementMapping.Actor(actor)
            .Int("@ServiceAreaId", serviceAreaId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@Name", input.Name.Trim(), 100)
            .SmallInt("@TravelMinutes", input.TravelMinutes is { } travel ? checked((short)travel) : null)
            .Bit("@IsActive", input.IsActive)
            .Texts("@Prefixes", input.Prefixes)
            .IdList("@StaffIds", input.StaffIds.Select(id => (long)id))
            .OutputInt("@SavedId");
        await db.ExecuteNonQueryAsync(KbProcedures.ServiceArea.Save, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@SavedId");
    }

    public Task<ServiceAreaMatch?> MatchAsync(int tenantId, long addressId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.ServiceArea.Match, async (reader, ct) =>
        {
            var area = await reader.ReadSingleOrDefaultAsync(r => (Id: r.GetInt32("ServiceAreaId"), Name: r.GetString("Name"),
                Travel: r.GetNullableInt16("TravelMinutes")), ct).ConfigureAwait(false);
            var staff = await reader.ReadAsync(r => r.GetInt32("StaffId"), ct).ConfigureAwait(false);
            return area == default ? null : new ServiceAreaMatch(area.Id, area.Name, area.Travel, staff.ToHashSet());
        }, new ParameterBuilder().Int("@TenantId", tenantId).BigInt("@AddressId", addressId), cancellationToken);
}

public sealed class SchedulePeriodRepository(IDatabaseExecutor db) : ISchedulePeriodRepository
{
    public Task<IReadOnlyList<SchedulePeriod>> ListAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.SchedulePeriod.List, r => new SchedulePeriod(
                r.GetInt32("SchedulePeriodId"), r.GetString("Name"), r.GetString("Kind"), r.GetDateOnly("StartLocalDate"), r.GetDateOnly("EndLocalDate"),
                r.GetBoolean("IsActive"), r.GetBytes("RowVersion")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> SaveAsync(Actor actor, int? schedulePeriodId, byte[]? expectedRowVersion, SchedulePeriodInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = ManagementMapping.Actor(actor)
            .Int("@SchedulePeriodId", schedulePeriodId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@Name", input.Name.Trim(), 100)
            .VarChar("@Kind", input.Kind, 10)
            .Date("@StartLocalDate", input.StartLocalDate)
            .Date("@EndLocalDate", input.EndLocalDate)
            .Bit("@IsActive", input.IsActive)
            .OutputInt("@SavedId");
        await db.ExecuteNonQueryAsync(KbProcedures.SchedulePeriod.Save, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@SavedId");
    }
}

public sealed class ServicePackageRepository(IDatabaseExecutor db) : IServicePackageRepository
{
    public Task<IReadOnlyList<ServicePackage>> ListAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.ServicePackage.List, r => new ServicePackage(
                r.GetInt32("ServicePackageId"), r.GetString("Name"), r.GetInt32("ServiceId"), r.GetString("ServiceName"), r.GetInt16("SessionCount"),
                r.GetDecimal("PriceAmount"), r.GetString("CurrencyCode"), r.GetNullableInt16("ValidityDays"), r.GetBoolean("IsActive"), r.GetBytes("RowVersion")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> SaveAsync(Actor actor, int? servicePackageId, byte[]? expectedRowVersion, ServicePackageInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = ManagementMapping.Actor(actor)
            .Int("@ServicePackageId", servicePackageId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@Name", input.Name.Trim(), 200)
            .Int("@ServiceId", input.ServiceId)
            .SmallInt("@SessionCount", checked((short)input.SessionCount))
            .Decimal("@PriceAmount", input.PriceAmount)
            .SmallInt("@ValidityDays", input.ValidityDays is { } days ? checked((short)days) : null)
            .Bit("@IsActive", input.IsActive)
            .OutputInt("@SavedId");
        await db.ExecuteNonQueryAsync(KbProcedures.ServicePackage.Save, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@SavedId");
    }
}

public sealed class ResourceCombinationRepository(IDatabaseExecutor db) : IResourceCombinationRepository
{
    public Task<IReadOnlyList<ResourceCombination>> ListAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.ResourceCombination.List, async (reader, ct) =>
        {
            var combinations = await reader.ReadAsync(r => (Id: r.GetInt32("ResourceCombinationId"), Type: r.GetInt32("ResourceTypeId"), Name: r.GetString("Name"),
                Active: r.GetBoolean("IsActive"), Sort: r.GetInt16("SortOrder"), RowVersion: r.GetBytes("RowVersion")), ct).ConfigureAwait(false);
            var members = await reader.ReadAsync(r => (Id: r.GetInt32("ResourceCombinationId"), ResourceId: r.GetInt32("ResourceId")), ct).ConfigureAwait(false);
            return (IReadOnlyList<ResourceCombination>)[.. combinations.Select(c => new ResourceCombination(c.Id, c.Type, c.Name, c.Active, c.Sort,
                [.. members.Where(m => m.Id == c.Id).Select(m => m.ResourceId)], c.RowVersion))];
        }, new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> SaveAsync(Actor actor, int? resourceCombinationId, byte[]? expectedRowVersion, ResourceCombinationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = ManagementMapping.Actor(actor)
            .Int("@ResourceCombinationId", resourceCombinationId)
            .Binary("@ExpectedRowVersion", expectedRowVersion, 8)
            .NVarChar("@Name", input.Name.Trim(), 200)
            .Bit("@IsActive", input.IsActive)
            .SmallInt("@SortOrder", input.SortOrder)
            .IdList("@ResourceIds", input.ResourceIds.Select(id => (long)id))
            .OutputInt("@SavedId");
        await db.ExecuteNonQueryAsync(KbProcedures.ResourceCombination.Save, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@SavedId");
    }
}
