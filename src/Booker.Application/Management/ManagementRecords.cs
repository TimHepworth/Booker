using Booker.Domain.Configuration;
using Booker.Domain.Management;

namespace Booker.Application.Management;

/// <summary>The tenant and the member acting in it. Always built from the verified server-side context, never from a form.</summary>
public readonly record struct Actor(int TenantId, long UserId);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int PageNumber, int PageSize)
{
    public int PageCount => PageSize <= 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;
}

// ---------------------------------------------------------------- Locations

public sealed record Location(
    int LocationId, Guid PublicId, string Name, string TimeZoneId, string? Phone, bool IsActive, int SortOrder,
    PostalAddress? Address, byte[] RowVersion);

public sealed record LocationClosure(long LocationClosureId, DateOnly StartDate, DateOnly EndDate, string? Reason);

public sealed record LocationDetails(Location Location, IReadOnlyList<WeeklyInterval> OpeningHours, IReadOnlyList<LocationClosure> Closures);

public sealed record LocationInput(string Name, string TimeZoneId, string? Phone, int SortOrder, PostalAddress? Address, bool IsActive = true);

// ---------------------------------------------------------------- Staff

public sealed record StaffMember(
    int StaffId, Guid PublicId, long? UserId, string DisplayName, string? Email, string? Phone, string ColourKey,
    bool IsBookable, bool IsActive, int SortOrder, byte[] RowVersion);

public sealed record StaffTimeOff(long StaffTimeOffId, DateTime StartUtc, DateTime EndUtc, TimeOffKind Kind, string? Note);

public sealed record StaffDetails(
    StaffMember Staff, IReadOnlyList<WeeklyInterval> Availability, IReadOnlyList<StaffTimeOff> UpcomingTimeOff,
    IReadOnlyList<int> ServiceIds, IReadOnlyList<int> LocationIds);

public sealed record StaffInput(
    string DisplayName, string? Email, string? Phone, string ColourKey, bool IsBookable, int SortOrder, long? UserId, bool IsActive = true);

// ---------------------------------------------------------------- Resources

/// <summary>A business's resource type. <see cref="Name"/> is null when the type came from the template and is named by the term Term.ResourceType.&lt;TypeKey&gt;.</summary>
public sealed record ResourceType(int ResourceTypeId, string TypeKey, string? Name, bool IsPooled, int DefaultCapacity, int SortOrder, bool IsActive);

public sealed record Resource(
    int ResourceId, Guid PublicId, int ResourceTypeId, string TypeKey, string? TypeName, int? LocationId, string Name, int Capacity,
    string ColourKey, bool IsBookable, bool IsActive, int SortOrder, byte[] RowVersion);

public sealed record ResourceClosure(long ResourceClosureId, DateTime StartUtc, DateTime EndUtc, string? Reason);

public sealed record ResourceDetails(Resource Resource, IReadOnlyList<WeeklyInterval> Availability, IReadOnlyList<ResourceClosure> UpcomingClosures);

public sealed record ResourceInput(
    int ResourceTypeId, int? LocationId, string Name, int Capacity, string ColourKey, bool IsBookable, int SortOrder, bool IsActive = true);

// ---------------------------------------------------------------- Services

public sealed record ServiceCategory(int ServiceCategoryId, string Name, int SortOrder);

/// <summary>
/// What a booking of the service needs: staff, or a number of resources of a type. It is held from
/// <see cref="OffsetMinutes"/> after the service starts for <see cref="DurationMinutes"/> (null = to the end of the service).
/// </summary>
public sealed record ServiceRequirement(RequirementKind Kind, int? ResourceTypeId, int Quantity, int OffsetMinutes = 0, int? DurationMinutes = null);

/// <summary>A staff member who provides the service, with their own price (or hourly rate) when they have one.</summary>
public sealed record ServiceStaffOption(int StaffId, decimal? PriceOverride);

/// <summary>A resource the service is limited to, with its own price (or hourly rate) when it has one.</summary>
public sealed record ServiceResourceOption(int ResourceId, decimal? PriceOverride);

public sealed record Service(
    int ServiceId, Guid PublicId, int? ServiceCategoryId, string? CategoryName, string Name, string? Description,
    int DurationMinutes, PricingMode PricingMode, decimal? PriceAmount, string CurrencyCode,
    int PreparationMinutes, int CleanupMinutes, int Capacity, string ColourKey, bool IsOnlineBookable, bool IsActive,
    int SortOrder, string? SourceServiceKey, int StaffCount, byte[] RowVersion);

public sealed record ServiceDetails(Service Service, IReadOnlyList<ServiceRequirement> Requirements, IReadOnlyList<int> StaffIds)
{
    /// <summary>The staff who provide the service, with their price overrides.</summary>
    public IReadOnlyList<ServiceStaffOption> StaffOptions { get; init; } = [.. StaffIds.Select(id => new ServiceStaffOption(id, null))];

    /// <summary>The resources the service is limited to; empty = any resource of the required type.</summary>
    public IReadOnlyList<ServiceResourceOption> ResourceOptions { get; init; } = [];
}

public sealed record ServiceInput(
    int? ServiceCategoryId, string Name, string? Description, int DurationMinutes, PricingMode PricingMode, decimal? PriceAmount,
    int PreparationMinutes, int CleanupMinutes, int Capacity, string ColourKey, bool IsOnlineBookable, int SortOrder,
    IReadOnlyList<ServiceRequirement> Requirements, string? SourceServiceKey = null, bool IsActive = true);

// ---------------------------------------------------------------- Customers

public sealed record CustomerSummary(long CustomerId, Guid PublicId, string DisplayName, string? Email, string? Phone, bool IsArchived);

public sealed record Customer(
    long CustomerId, Guid PublicId, string DisplayName, string? GivenName, string? FamilyName, string? Email, string? Phone,
    string? PreferredCulture, bool SmsReminders, bool EmailReminders, bool IsArchived, DateTime CreatedUtc,
    PostalAddress? Address, byte[] RowVersion)
{
    /// <summary>The stored address row, used as the place of appointments at the customer's premises.</summary>
    public long? AddressId { get; init; }
}

public sealed record CustomerContact(long CustomerContactId, ContactKind Kind, string? Label, string Value);

public sealed record CustomerNote(long CustomerNoteId, string Body, bool IsConfidential, DateTime CreatedUtc, long CreatedByUserId, string? CreatedByName);

public sealed record ServiceRecipient(long ServiceRecipientId, Guid PublicId, string RecipientTypeKey, string DisplayName, bool IsArchived, byte[] RowVersion);

public sealed record CustomerDetails(
    Customer Customer, IReadOnlyList<CustomerContact> Contacts, IReadOnlyList<CustomerNote> Notes, IReadOnlyList<ServiceRecipient> Recipients);

public sealed record CustomerInput(
    string DisplayName, string? GivenName, string? FamilyName, string? Email, string? Phone, string? PreferredCulture,
    bool SmsReminders, bool EmailReminders, PostalAddress? Address);

// ---------------------------------------------------------------- Onboarding

public sealed record OnboardingState(
    int Step, short? IndustryId, int? TemplateVersionId, int LocationCount, int StaffCount, int ServiceCount, int ResourceCount);

/// <summary>One entry of a record's history (from the audit log).</summary>
public sealed record HistoryEntry(long AuditLogId, string Action, DateTime OccurredUtc, string? ActorName);

/// <summary>Resources of one type that can be booked together as one larger space.</summary>
public sealed record ResourceCombination(
    int ResourceCombinationId, int ResourceTypeId, string Name, bool IsActive, short SortOrder, IReadOnlyList<int> ResourceIds, byte[] RowVersion);
