using Booker.Domain.Configuration;
using Booker.Domain.Management;

namespace Booker.Application.Management;

/// <summary>
/// Business-management persistence (Phase 3). Every write passes the acting member; the stored procedures check the
/// member's permission and that every referenced row belongs to the same tenant.
/// </summary>
public interface ILocationRepository
{
    Task<IReadOnlyList<Location>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<LocationDetails?> GetAsync(int tenantId, int locationId, CancellationToken cancellationToken = default);

    Task<int> CreateAsync(Actor actor, LocationInput input, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(Actor actor, int locationId, byte[] expectedRowVersion, LocationInput input, CancellationToken cancellationToken = default);

    Task ReplaceOpeningHoursAsync(Actor actor, int locationId, IReadOnlyCollection<WeeklyInterval> hours, CancellationToken cancellationToken = default);

    Task<long> AddClosureAsync(Actor actor, int locationId, DateOnly startDate, DateOnly endDate, string? reason, CancellationToken cancellationToken = default);

    Task RemoveClosureAsync(Actor actor, long locationClosureId, CancellationToken cancellationToken = default);
}

public interface IStaffRepository
{
    Task<IReadOnlyList<StaffMember>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<StaffDetails?> GetAsync(int tenantId, int staffId, CancellationToken cancellationToken = default);

    Task<int> CreateAsync(Actor actor, StaffInput input, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(Actor actor, int staffId, byte[] expectedRowVersion, StaffInput input, CancellationToken cancellationToken = default);

    Task ReplaceAvailabilityAsync(Actor actor, int staffId, IReadOnlyCollection<WeeklyInterval> intervals, CancellationToken cancellationToken = default);

    Task<long> AddTimeOffAsync(Actor actor, int staffId, DateTime startUtc, DateTime endUtc, TimeOffKind kind, string? note, CancellationToken cancellationToken = default);

    Task RemoveTimeOffAsync(Actor actor, long staffTimeOffId, CancellationToken cancellationToken = default);

    Task ReplaceServicesAsync(Actor actor, int staffId, IEnumerable<int> serviceIds, CancellationToken cancellationToken = default);

    Task ReplaceLocationsAsync(Actor actor, int staffId, IEnumerable<int> locationIds, CancellationToken cancellationToken = default);
}

public interface IResourceRepository
{
    Task<IReadOnlyList<ResourceType>> ListTypesAsync(int tenantId, CancellationToken cancellationToken = default);

    Task<int> CreateTypeAsync(Actor actor, string typeKey, string name, bool isPooled, int defaultCapacity, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Resource>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<ResourceDetails?> GetAsync(int tenantId, int resourceId, CancellationToken cancellationToken = default);

    Task<int> CreateAsync(Actor actor, ResourceInput input, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(Actor actor, int resourceId, byte[] expectedRowVersion, ResourceInput input, CancellationToken cancellationToken = default);

    Task ReplaceAvailabilityAsync(Actor actor, int resourceId, IReadOnlyCollection<WeeklyInterval> intervals, CancellationToken cancellationToken = default);

    Task<long> AddClosureAsync(Actor actor, int resourceId, DateTime startUtc, DateTime endUtc, string? reason, CancellationToken cancellationToken = default);

    Task RemoveClosureAsync(Actor actor, long resourceClosureId, CancellationToken cancellationToken = default);
}

public interface IServiceRepository
{
    Task<IReadOnlyList<ServiceCategory>> ListCategoriesAsync(int tenantId, CancellationToken cancellationToken = default);

    /// <summary>Creates a category when <paramref name="serviceCategoryId"/> is null, otherwise renames it.</summary>
    Task<int> SaveCategoryAsync(Actor actor, int? serviceCategoryId, string name, int sortOrder, CancellationToken cancellationToken = default);

    Task DeleteCategoryAsync(Actor actor, int serviceCategoryId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Service>> ListAsync(int tenantId, bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<ServiceDetails?> GetAsync(int tenantId, int serviceId, CancellationToken cancellationToken = default);

    Task<int> CreateAsync(Actor actor, ServiceInput input, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(Actor actor, int serviceId, byte[] expectedRowVersion, ServiceInput input, CancellationToken cancellationToken = default);

    /// <summary>Sets or clears a staff member's own price (or hourly rate) for a service they provide.</summary>
    Task SetStaffPriceAsync(Actor actor, int serviceId, int staffId, decimal? priceOverride, CancellationToken cancellationToken = default);

    /// <summary>Limits the service to these resources, with optional prices; an empty list removes the limit.</summary>
    Task ReplaceResourcesAsync(Actor actor, int serviceId, IEnumerable<ServiceResourceOption> resources, CancellationToken cancellationToken = default);

    Task ReplaceStaffAsync(Actor actor, int serviceId, IEnumerable<int> staffIds, CancellationToken cancellationToken = default);
}

public interface ICustomerRepository
{
    Task<PagedResult<CustomerSummary>> SearchAsync(int tenantId, string? search, bool includeArchived, int pageNumber, int pageSize, CancellationToken cancellationToken = default);

    Task<CustomerDetails?> GetAsync(int tenantId, long customerId, bool includeConfidentialNotes, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HistoryEntry>> HistoryAsync(int tenantId, long customerId, int maxRows = 50, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(Actor actor, CustomerInput input, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateAsync(Actor actor, long customerId, byte[] expectedRowVersion, CustomerInput input, CancellationToken cancellationToken = default);

    Task SetArchivedAsync(Actor actor, long customerId, bool isArchived, CancellationToken cancellationToken = default);

    Task<long> AddContactAsync(Actor actor, long customerId, ContactKind kind, string? label, string value, CancellationToken cancellationToken = default);

    Task RemoveContactAsync(Actor actor, long customerContactId, CancellationToken cancellationToken = default);

    Task<long> AddNoteAsync(Actor actor, long customerId, string body, bool isConfidential, CancellationToken cancellationToken = default);

    Task RemoveNoteAsync(Actor actor, long customerNoteId, CancellationToken cancellationToken = default);

    Task<long> CreateRecipientAsync(Actor actor, long customerId, string recipientTypeKey, string displayName, CancellationToken cancellationToken = default);

    Task<byte[]> UpdateRecipientAsync(Actor actor, long serviceRecipientId, byte[] expectedRowVersion, string displayName, bool isArchived, CancellationToken cancellationToken = default);
}

public interface IOnboardingRepository
{
    Task<OnboardingState?> GetAsync(int tenantId, CancellationToken cancellationToken = default);

    /// <summary>Moves the business forward to <paramref name="onboardingStep"/>. The stored step never goes backwards.</summary>
    Task SetStepAsync(Actor actor, int onboardingStep, CancellationToken cancellationToken = default);
}
