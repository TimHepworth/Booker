using Booker.Application.Management;
using Booker.Domain.Management;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class ResourceRepository(IDatabaseExecutor db) : IResourceRepository
{
    private static Resource Map(DbRecord r) => new(
        r.GetInt32("ResourceId"), r.GetGuid("PublicId"), r.GetInt32("ResourceTypeId"), r.GetString("TypeKey"), r.GetNullableString("TypeName"),
        r.GetNullableInt32("LocationId"), r.GetString("Name"), r.GetInt16("Capacity"), r.GetString("ColourKey"), r.GetBoolean("IsBookable"),
        r.GetBoolean("IsActive"), r.GetInt16("SortOrder"), r.GetBytes("RowVersion"));

    public Task<IReadOnlyList<ResourceType>> ListTypesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.ResourceType.List,
            r => new ResourceType(r.GetInt32("ResourceTypeId"), r.GetString("TypeKey"), r.GetNullableString("Name"), r.GetBoolean("IsPooled"),
                r.GetInt16("DefaultCapacity"), r.GetInt16("SortOrder"), r.GetBoolean("IsActive")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> CreateTypeAsync(Actor actor, string typeKey, string name, bool isPooled, int defaultCapacity, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .VarChar("@TypeKey", typeKey, 50)
            .NVarChar("@Name", name.Trim(), 100)
            .Bit("@IsPooled", isPooled)
            .SmallInt("@DefaultCapacity", checked((short)defaultCapacity))
            .OutputInt("@ResourceTypeId");
        await db.ExecuteNonQueryAsync(KbProcedures.ResourceType.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@ResourceTypeId");
    }

    public Task<IReadOnlyList<Resource>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Resource.List, Map,
            new ParameterBuilder().Int("@TenantId", tenantId).Bit("@IncludeInactive", includeInactive), cancellationToken);

    public Task<ResourceDetails?> GetAsync(int tenantId, int resourceId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Resource.Get, async (reader, ct) =>
        {
            var resource = await reader.ReadSingleOrDefaultAsync(Map, ct).ConfigureAwait(false);
            var availability = await reader.ReadAsync(Interval, ct).ConfigureAwait(false);
            var closures = await reader.ReadAsync(r => new ResourceClosure(
                r.GetInt64("ResourceClosureId"), r.GetUtcDateTime("StartUtc"), r.GetUtcDateTime("EndUtc"), r.GetNullableString("Reason")), ct).ConfigureAwait(false);
            return resource is null ? null : new ResourceDetails(resource, availability, closures);
        }, new ParameterBuilder().Int("@TenantId", tenantId).Int("@ResourceId", resourceId), cancellationToken);

    public async Task<int> CreateAsync(Actor actor, ResourceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor), input).OutputInt("@ResourceId");
        await db.ExecuteNonQueryAsync(KbProcedures.Resource.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@ResourceId");
    }

    public async Task<byte[]> UpdateAsync(Actor actor, int resourceId, byte[] expectedRowVersion, ResourceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor).Int("@ResourceId", resourceId).Binary("@ExpectedRowVersion", expectedRowVersion, 8), input)
            .Bit("@IsActive", input.IsActive);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Resource.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return RowVersionOrThrow(rowVersion, KbProcedures.Resource.Update);
    }

    private static ParameterBuilder Common(ParameterBuilder p, ResourceInput input) => p
        .Int("@ResourceTypeId", input.ResourceTypeId)
        .Int("@LocationId", input.LocationId)
        .NVarChar("@Name", input.Name.Trim(), 200)
        .SmallInt("@Capacity", checked((short)input.Capacity))
        .VarChar("@ColourKey", input.ColourKey, 20)
        .Bit("@IsBookable", input.IsBookable)
        .SmallInt("@SortOrder", checked((short)input.SortOrder));

    public Task ReplaceAvailabilityAsync(Actor actor, int resourceId, IReadOnlyCollection<WeeklyInterval> intervals, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.ResourceAvailability.Replace,
            ManagementMapping.Actor(actor).Int("@ResourceId", resourceId).WeeklyIntervals("@Intervals", intervals), cancellationToken);

    public async Task<long> AddClosureAsync(Actor actor, int resourceId, DateTime startUtc, DateTime endUtc, string? reason, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .Int("@ResourceId", resourceId)
            .DateTime2("@StartUtc", startUtc)
            .DateTime2("@EndUtc", endUtc)
            .NVarChar("@Reason", Clean(reason), 200)
            .OutputBigInt("@ResourceClosureId");
        await db.ExecuteNonQueryAsync(KbProcedures.ResourceClosure.Add, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<long>("@ResourceClosureId");
    }

    public Task RemoveClosureAsync(Actor actor, long resourceClosureId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.ResourceClosure.Remove,
            ManagementMapping.Actor(actor).BigInt("@ResourceClosureId", resourceClosureId), cancellationToken);
}
