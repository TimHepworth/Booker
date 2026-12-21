using Booker.Application.Booking;
using Booker.Application.Management;

namespace Booker.Web.Models;

public sealed class PackagesPageModel
{
    public IReadOnlyList<ServicePackage> Packages { get; init; } = [];

    public IReadOnlyList<Service> Services { get; init; } = [];
}

public sealed class PackageForm
{
    public int? Id { get; set; }

    public string? RowVersion { get; set; }

    public string? Name { get; set; }

    public int? ServiceId { get; set; }

    public int? SessionCount { get; set; }

    public decimal? Price { get; set; }

    public int? ValidityDays { get; set; }

    public bool IsActive { get; set; }
}

public sealed class ServiceAreasPageModel
{
    public IReadOnlyList<ServiceArea> Areas { get; init; } = [];

    public IReadOnlyList<StaffMember> Staff { get; init; } = [];
}

public sealed class ServiceAreaForm
{
    public int? Id { get; set; }

    public string? RowVersion { get; set; }

    public string? Name { get; set; }

    public int? TravelMinutes { get; set; }

    public string? Prefixes { get; set; }

    public List<int>? StaffIds { get; set; }

    public bool IsActive { get; set; }
}

public sealed class SchedulePeriodsPageModel
{
    public IReadOnlyList<SchedulePeriod> Periods { get; init; } = [];

    public IReadOnlyList<string> Kinds { get; init; } = [];
}

public sealed class SchedulePeriodForm
{
    public int? Id { get; set; }

    public string? RowVersion { get; set; }

    public string? Name { get; set; }

    public string? Kind { get; set; }

    public DateOnly? StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public bool IsActive { get; set; }
}

public sealed class ResourceCombinationsPageModel
{
    public IReadOnlyList<ResourceCombination> Combinations { get; init; } = [];

    public IReadOnlyList<Resource> Resources { get; init; } = [];
}

public sealed class ResourceCombinationForm
{
    public int? Id { get; set; }

    public string? RowVersion { get; set; }

    public string? Name { get; set; }

    public short SortOrder { get; set; }

    public List<int>? ResourceIds { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>A customer's prepaid packages and the packages that can be sold to them (customer details page).</summary>
public sealed class CustomerPackagesModel
{
    public IReadOnlyList<CustomerPackage> Owned { get; init; } = [];

    public IReadOnlyList<ServicePackage> ForSale { get; init; } = [];
}
