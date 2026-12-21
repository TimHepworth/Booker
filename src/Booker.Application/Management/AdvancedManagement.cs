namespace Booker.Application.Management;

/// <summary>An area that mobile staff cover, matched on postal-code prefixes, with an optional travel time.</summary>
public sealed record ServiceArea(
    int ServiceAreaId, string Name, int? TravelMinutes, bool IsActive, IReadOnlyList<string> Prefixes, IReadOnlyList<int> StaffIds, byte[] RowVersion);

public sealed record ServiceAreaInput(string Name, int? TravelMinutes, bool IsActive, IReadOnlyList<string> Prefixes, IReadOnlyList<int> StaffIds);

/// <summary>The area an address falls in (the longest matching prefix wins) and who covers it.</summary>
public sealed record ServiceAreaMatch(int ServiceAreaId, string Name, int? TravelMinutes, IReadOnlySet<int> StaffIds);

public interface IServiceAreaRepository
{
    Task<IReadOnlyList<ServiceArea>> ListAsync(int tenantId, CancellationToken cancellationToken = default);

    /// <summary>Creates (null id) or updates an area, its prefixes and its staff in one step. Returns its id.</summary>
    Task<int> SaveAsync(Actor actor, int? serviceAreaId, byte[]? expectedRowVersion, ServiceAreaInput input, CancellationToken cancellationToken = default);

    Task<ServiceAreaMatch?> MatchAsync(int tenantId, long addressId, CancellationToken cancellationToken = default);
}

/// <summary>A named range of local dates (a term, a season, a course).</summary>
public sealed record SchedulePeriod(int SchedulePeriodId, string Name, string Kind, DateOnly StartLocalDate, DateOnly EndLocalDate, bool IsActive, byte[] RowVersion);

public sealed record SchedulePeriodInput(string Name, string Kind, DateOnly StartLocalDate, DateOnly EndLocalDate, bool IsActive);

public interface ISchedulePeriodRepository
{
    Task<IReadOnlyList<SchedulePeriod>> ListAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<int> SaveAsync(Actor actor, int? schedulePeriodId, byte[]? expectedRowVersion, SchedulePeriodInput input, CancellationToken cancellationToken = default);
}

/// <summary>A number of sessions of one service sold together.</summary>
public sealed record ServicePackage(
    int ServicePackageId, string Name, int ServiceId, string ServiceName, int SessionCount, decimal PriceAmount, string CurrencyCode, int? ValidityDays,
    bool IsActive, byte[] RowVersion);

public sealed record ServicePackageInput(string Name, int ServiceId, int SessionCount, decimal PriceAmount, int? ValidityDays, bool IsActive);

public interface IServicePackageRepository
{
    Task<IReadOnlyList<ServicePackage>> ListAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<int> SaveAsync(Actor actor, int? servicePackageId, byte[]? expectedRowVersion, ServicePackageInput input, CancellationToken cancellationToken = default);
}

public sealed record ResourceCombinationInput(string Name, bool IsActive, short SortOrder, IReadOnlyList<int> ResourceIds);

public interface IResourceCombinationRepository
{
    Task<IReadOnlyList<ResourceCombination>> ListAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<int> SaveAsync(Actor actor, int? resourceCombinationId, byte[]? expectedRowVersion, ResourceCombinationInput input, CancellationToken cancellationToken = default);
}
