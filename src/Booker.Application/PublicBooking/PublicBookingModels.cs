using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Domain.Configuration;
using Booker.Domain.Management;

namespace Booker.Application.PublicBooking;

/// <summary>What a visitor may see of a business: resolved from the slug of its booking page.</summary>
public sealed record PublicBusiness(int TenantId, Guid PublicId, string Slug, string DisplayName, string TimeZoneId, string DefaultCulture, string CurrencyCode);

/// <summary>A scheduled group session with places left.</summary>
public sealed record PublicSession(long AppointmentId, Guid PublicId, DateTime StartUtc, DateTime EndUtc, int Capacity, int PlacesTaken, string? StaffName)
{
    public int PlacesLeft => Capacity - PlacesTaken;
}

/// <summary>The customer's own details from the booking form.</summary>
public sealed record PublicCustomerInput(
    string Name, string Email, string? Phone, string? Culture, PostalAddress? Address, string? RecipientTypeKey, string? RecipientName);

public sealed record PublicCustomerIds(long CustomerId, long? AddressId, long? ServiceRecipientId);

public interface IPublicBookingRepository
{
    Task<PublicBusiness?> FindBusinessAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Finds the business's customer with the email or adds one; stores the address and recipient given.</summary>
    Task<PublicCustomerIds> SaveCustomerAsync(int tenantId, PublicCustomerInput input, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublicSession>> ListSessionsAsync(int tenantId, int serviceId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}

/// <summary>A service a customer can book online.</summary>
public sealed record PublicService(
    int ServiceId, Guid PublicId, string Name, string? Description, string? CategoryName, int DurationMinutes, PricingMode PricingMode,
    decimal? Price, string CurrencyCode, int Capacity, bool IsSession, bool NeedsStaff, IReadOnlyList<int> StaffIds, IReadOnlyList<int> ResourceTypeIds);

public sealed record PublicStaff(int StaffId, Guid PublicId, string Name);

public sealed record PublicResource(int ResourceId, Guid PublicId, int ResourceTypeId, string Name, int Capacity);

/// <summary>Everything the booking page offers, read once per request.</summary>
public sealed record PublicCatalogue(
    PublicBusiness Business,
    BookingConfiguration Configuration,
    ResolvedConfiguration Resolved,
    IReadOnlyList<PublicService> Services,
    IReadOnlyList<PublicStaff> Staff,
    IReadOnlyList<PublicResource> Resources,
    IReadOnlyList<CustomFieldDefinition> Fields)
{
    public PublicService? Service(Guid? publicId) => publicId is null ? null : Services.FirstOrDefault(s => s.PublicId == publicId);

    public PublicStaff? StaffMember(Guid? publicId) => publicId is null ? null : Staff.FirstOrDefault(s => s.PublicId == publicId);

    public PublicResource? Resource(Guid? publicId) => publicId is null ? null : Resources.FirstOrDefault(r => r.PublicId == publicId);

    /// <summary>The staff who provide the service and can be booked.</summary>
    public IReadOnlyList<PublicStaff> StaffFor(PublicService service) => [.. Staff.Where(s => service.StaffIds.Contains(s.StaffId))];

    /// <summary>The resources of the types the service needs.</summary>
    public IReadOnlyList<PublicResource> ResourcesFor(PublicService service) => [.. Resources.Where(r => service.ResourceTypeIds.Contains(r.ResourceTypeId))];
}

/// <summary>The customer's choices so far, by public id. Nothing in it is trusted: the service checks each one.</summary>
public sealed record PublicChoice
{
    public Guid? Service { get; init; }

    public Guid? Staff { get; init; }

    public Guid? Resource { get; init; }

    public int? Duration { get; init; }

    /// <summary>A group session to join.</summary>
    public Guid? Session { get; init; }

    public DateTime? StartUtc { get; init; }

    public int Places { get; init; } = 1;

    public string? Recipient { get; init; }
}

public sealed record PublicDetails(
    string Name, string Email, string? Phone, string Culture, PostalAddress? Address, IReadOnlyList<CustomFieldValue> FieldValues);

/// <summary>What the customer is about to book, priced and checked by the server.</summary>
public sealed record PublicQuote(
    PublicService Service, DateTime StartUtc, DateTime EndUtc, string TimeZoneId, decimal? Price, decimal Deposit, string CurrencyCode,
    IReadOnlyList<string> StaffNames, PublicSession? Session, int Places);

public sealed record PublicConfirmation(
    long AppointmentId, Guid AppointmentPublicId, string BookingReference, long CustomerId, PublicQuote Quote, string StatusCode)
{
    /// <summary>Set when the booking is held until the customer pays on Stripe.</summary>
    public long? PaymentCheckoutId { get; init; }

    public Uri? PaymentUrl { get; init; }
}

/// <summary>A booking as its customer sees it on the manage page.</summary>
public sealed record PublicBookingView(
    string BookingReference, IReadOnlyList<string> ServiceNames, IReadOnlyList<string> StaffNames, DateTime StartUtc, DateTime EndUtc,
    string TimeZoneId, string StatusCode, decimal? Price, string CurrencyCode, int Places, bool IsCancelled, bool CanCancel, DateTime CancelByUtc);
