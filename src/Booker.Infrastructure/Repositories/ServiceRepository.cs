using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Infrastructure.Data;
using static Booker.Infrastructure.Repositories.ManagementMapping;

namespace Booker.Infrastructure.Repositories;

public sealed class ServiceRepository(IDatabaseExecutor db) : IServiceRepository
{
    private static Service Map(DbRecord r) => new(
        r.GetInt32("ServiceId"), r.GetGuid("PublicId"), r.GetNullableInt32("ServiceCategoryId"), r.GetNullableString("CategoryName"),
        r.GetString("Name"), r.GetNullableString("Description"), r.GetInt16("DurationMinutes"), r.GetEnum<PricingMode>("PricingMode"),
        r.GetNullableDecimal("PriceAmount"), r.GetString("CurrencyCode"), r.GetInt16("PreparationMinutes"), r.GetInt16("CleanupMinutes"),
        r.GetInt16("Capacity"), r.GetString("ColourKey"), r.GetBoolean("IsOnlineBookable"), r.GetBoolean("IsActive"), r.GetInt16("SortOrder"),
        r.GetNullableString("SourceServiceKey"), r.GetInt32("StaffCount"), r.GetBytes("RowVersion"));

    public Task<IReadOnlyList<ServiceCategory>> ListCategoriesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.ServiceCategory.List,
            r => new ServiceCategory(r.GetInt32("ServiceCategoryId"), r.GetString("Name"), r.GetInt16("SortOrder")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public async Task<int> SaveCategoryAsync(Actor actor, int? serviceCategoryId, string name, int sortOrder, CancellationToken cancellationToken = default)
    {
        var p = ManagementMapping.Actor(actor)
            .Int("@ServiceCategoryId", serviceCategoryId)
            .NVarChar("@Name", name.Trim(), 100)
            .SmallInt("@SortOrder", checked((short)sortOrder))
            .OutputInt("@SavedId");
        await db.ExecuteNonQueryAsync(KbProcedures.ServiceCategory.Save, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@SavedId");
    }

    public Task DeleteCategoryAsync(Actor actor, int serviceCategoryId, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.ServiceCategory.Delete,
            ManagementMapping.Actor(actor).Int("@ServiceCategoryId", serviceCategoryId), cancellationToken);

    public Task<IReadOnlyList<Service>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
        db.QueryAsync(KbProcedures.Service.List, Map,
            new ParameterBuilder().Int("@TenantId", tenantId).Bit("@IncludeInactive", includeInactive), cancellationToken);

    public Task<ServiceDetails?> GetAsync(int tenantId, int serviceId, CancellationToken cancellationToken = default) =>
        db.QueryMultipleAsync(KbProcedures.Service.Get, async (reader, ct) =>
        {
            var service = await reader.ReadSingleOrDefaultAsync(Map, ct).ConfigureAwait(false);
            var requirements = await reader.ReadAsync(r => new ServiceRequirement(
                r.GetEnum<RequirementKind>("Kind"), r.GetNullableInt32("ResourceTypeId"), r.GetByte("Quantity"),
                r.GetInt16("OffsetMinutes"), r.GetNullableInt16("DurationMinutes")), ct).ConfigureAwait(false);
            var staff = await reader.ReadAsync(r => new ServiceStaffOption(Id32(r), r.GetNullableDecimal("PriceOverride")), ct).ConfigureAwait(false);
            var resources = await reader.ReadAsync(r => new ServiceResourceOption(Id32(r), r.GetNullableDecimal("PriceOverride")), ct).ConfigureAwait(false);
            return service is null
                ? null
                : new ServiceDetails(service with { StaffCount = staff.Count }, requirements, [.. staff.Select(s => s.StaffId)])
                {
                    StaffOptions = staff,
                    ResourceOptions = resources,
                };
        }, new ParameterBuilder().Int("@TenantId", tenantId).Int("@ServiceId", serviceId), cancellationToken);

    public async Task<int> CreateAsync(Actor actor, ServiceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor), input)
            .VarChar("@SourceServiceKey", input.SourceServiceKey, 50)
            .OutputInt("@ServiceId");
        await db.ExecuteNonQueryAsync(KbProcedures.Service.Create, p, cancellationToken).ConfigureAwait(false);
        return p.GetOutput<int>("@ServiceId");
    }

    public async Task<byte[]> UpdateAsync(Actor actor, int serviceId, byte[] expectedRowVersion, ServiceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var p = Common(ManagementMapping.Actor(actor).Int("@ServiceId", serviceId).Binary("@ExpectedRowVersion", expectedRowVersion, 8), input)
            .Bit("@IsActive", input.IsActive);
        var rowVersion = await db.QuerySingleAsync(KbProcedures.Service.Update, r => r.GetBytes("RowVersion"), p, cancellationToken).ConfigureAwait(false);
        return RowVersionOrThrow(rowVersion, KbProcedures.Service.Update);
    }

    private static ParameterBuilder Common(ParameterBuilder p, ServiceInput input) => p
        .Int("@ServiceCategoryId", input.ServiceCategoryId)
        .NVarChar("@Name", input.Name.Trim(), 200)
        .NVarChar("@Description", Clean(input.Description), 2000)
        .SmallInt("@DurationMinutes", checked((short)input.DurationMinutes))
        .VarChar("@PricingMode", input.PricingMode.ToString(), 10)
        .Decimal("@PriceAmount", input.PricingMode == PricingMode.Free ? null : input.PriceAmount)
        .SmallInt("@PreparationMinutes", checked((short)input.PreparationMinutes))
        .SmallInt("@CleanupMinutes", checked((short)input.CleanupMinutes))
        .SmallInt("@Capacity", checked((short)input.Capacity))
        .VarChar("@ColourKey", input.ColourKey, 20)
        .Bit("@IsOnlineBookable", input.IsOnlineBookable)
        .SmallInt("@SortOrder", checked((short)input.SortOrder))
        .ServiceRequirements("@Requirements", input.Requirements);

    public Task SetStaffPriceAsync(Actor actor, int serviceId, int staffId, decimal? priceOverride, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StaffService.SetPrice,
            ManagementMapping.Actor(actor).Int("@StaffId", staffId).Int("@ServiceId", serviceId).Decimal("@PriceOverride", priceOverride), cancellationToken);

    public Task ReplaceResourcesAsync(Actor actor, int serviceId, IEnumerable<ServiceResourceOption> resources, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.ServiceResource.Replace,
            ManagementMapping.Actor(actor).Int("@ServiceId", serviceId).IdAmounts("@Resources", resources.Select(r => ((long)r.ResourceId, r.PriceOverride))),
            cancellationToken);

    public Task ReplaceStaffAsync(Actor actor, int serviceId, IEnumerable<int> staffIds, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.StaffService.ReplaceForService,
            ManagementMapping.Actor(actor).Int("@ServiceId", serviceId).IdList("@StaffIds", staffIds.Select(i => (long)i)), cancellationToken);
}
