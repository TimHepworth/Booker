using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Booker.Application.Booking;
using Booker.Application.PublicBooking;
using Booker.Domain.Booking;

namespace Booker.Web.Models;

/// <summary>The steps of the public booking page. Date and DateTime share one step, Time.</summary>
public enum PublicStep
{
    Service,
    Class,
    Resource,
    Staff,
    Duration,
    Time,
    Participants,
    Recipient,
    Details,
    Review,
}

/// <summary>The customer's choices as they travel in links and hidden fields (all public ids, all re-checked).</summary>
public sealed class PublicChoiceForm
{
    public Guid? Service { get; set; }

    /// <summary>A staff member's public id, or "any".</summary>
    public string? Staff { get; set; }

    /// <summary>A resource's public id, or "any".</summary>
    public string? Resource { get; set; }

    public int? Duration { get; set; }

    public Guid? Session { get; set; }

    /// <summary>The chosen start as Unix seconds (UTC).</summary>
    public long? Start { get; set; }

    public int? Places { get; set; }

    /// <summary>Who or what the booking is for; empty when the customer skipped it.</summary>
    public string? Recipient { get; set; }

    /// <summary>Whether the recipient step has been answered (it may be answered with nothing).</summary>
    public bool RecipientAnswered { get; set; }

    public PublicChoice ToChoice() => new()
    {
        Service = Service,
        Staff = Guid.TryParse(Staff, out var staff) ? staff : null,
        Resource = Guid.TryParse(Resource, out var resource) ? resource : null,
        Duration = Duration,
        Session = Session,
        StartUtc = Start is { } s && s > 0 && s < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : null,
        Places = Places ?? 1,
        Recipient = string.IsNullOrWhiteSpace(Recipient) ? null : Recipient.Trim(),
    };

    public PublicChoiceForm Clone() => (PublicChoiceForm)MemberwiseClone();

    /// <summary>The query string that carries these choices (and an optional date being browsed).</summary>
    public string Query(DateOnly? date = null)
    {
        var parts = new List<string>();
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                parts.Add(name + "=" + Uri.EscapeDataString(value));
            }
        }

        Add("service", Service?.ToString());
        Add("staff", Staff);
        Add("resource", Resource);
        Add("duration", Duration?.ToString(CultureInfo.InvariantCulture));
        Add("session", Session?.ToString());
        Add("start", Start?.ToString(CultureInfo.InvariantCulture));
        Add("places", Places?.ToString(CultureInfo.InvariantCulture));
        if (RecipientAnswered)
        {
            Add("recipient", Recipient ?? string.Empty);
        }

        Add("date", date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return parts.Count == 0 ? string.Empty : "?" + string.Join('&', parts);
    }
}

/// <summary>The customer's own details.</summary>
public sealed class PublicDetailsForm
{
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Public.Name")]
    public string? Name { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [EmailAddress(ErrorMessage = "Validation.Email")]
    [StringLength(256, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Public.Email")]
    public string? Email { get; set; }

    [StringLength(40, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Field.Phone")]
    public string? Phone { get; set; }

    [StringLength(200, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Field.AddressLine1")]
    public string? AddressLine1 { get; set; }

    [StringLength(200, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Field.AddressLine2")]
    public string? AddressLine2 { get; set; }

    [StringLength(100, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Field.City")]
    public string? City { get; set; }

    [StringLength(20, ErrorMessage = "Validation.MaxLength")]
    [Display(Name = "Field.PostalCode")]
    public string? PostalCode { get; set; }

    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Honeypot: hidden from people, filled in by bots.</summary>
    public string? Website { get; set; }

    /// <summary>When the details form was shown (signed), for the time-to-submit check.</summary>
    public string? Issued { get; set; }

    public bool Agree { get; set; }
}

/// <summary>A row of the "your booking so far" summary, with a link to change it.</summary>
public sealed record PublicSummaryRow(string Label, string Value, string? ChangeUrl);

/// <summary>One day of available times.</summary>
public sealed record PublicDay(DateOnly Date, IReadOnlyList<PublicTime> Times);

public sealed record PublicTime(DateTime StartUtc, string Label, string Url, string? Detail);

public sealed class PublicBookingPage
{
    public required PublicCatalogue Catalogue { get; init; }

    public required PublicChoiceForm Choice { get; init; }

    public required PublicStep Step { get; init; }

    public required Func<string, bool, string> Term { get; init; }

    public string BaseUrl => "/book/" + Catalogue.Business.Slug;

    public IReadOnlyList<PublicSummaryRow> Summary { get; set; } = [];

    public IReadOnlyList<PublicService> Services { get; set; } = [];

    public IReadOnlyList<(string Url, string Name)> StaffOptions { get; set; } = [];

    public IReadOnlyList<(string Url, string Name, string? Detail)> ResourceOptions { get; set; } = [];

    public IReadOnlyList<(string Url, int Minutes)> DurationOptions { get; set; } = [];

    public IReadOnlyList<PublicDay> Days { get; set; } = [];

    public DateOnly FromDate { get; set; }

    public string? PreviousUrl { get; set; }

    public string? NextUrl { get; set; }

    public IReadOnlyList<(string Url, int Places)> PlaceOptions { get; set; } = [];

    public PublicDetailsForm Details { get; set; } = new();

    public CustomFieldsModel? Fields { get; set; }

    public bool AsksAddress { get; set; }

    public bool AddressRequired { get; set; }

    public PublicQuote? Quote { get; set; }

    /// <summary>The business can take the deposit or prepayment this booking needs online (Stripe Connect ready).</summary>
    public bool CanPay { get; set; }

    public string? Error { get; set; }

    public string Url(PublicChoiceForm choice, DateOnly? date = null) => BaseUrl + choice.Query(date);

    public static string LocalTime(DateTime utc, string timeZoneId, string format) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), BookingClock.Zone(timeZoneId)).ToString(format, CultureInfo.CurrentCulture);
}

/// <summary>The confirmation and manage pages.</summary>
public sealed class PublicBookingResultPage
{
    public required PublicBusiness Business { get; init; }

    public required PublicBookingView Booking { get; init; }

    public required string ManageUrl { get; init; }

    public required Func<string, bool, string> Term { get; init; }

    public bool JustBooked { get; init; }

    public bool JustCancelled { get; init; }

    public string? Error { get; set; }
}

public enum PublicPaymentState
{
    Waiting,
    Confirmed,
    NotPaid,
    Refunded,
}

/// <summary>The page Stripe returns the customer to while the payment is confirmed (Phase 10).</summary>
public sealed class PublicPaymentPage
{
    public required PublicBusiness Business { get; init; }

    public required PublicPaymentState State { get; init; }

    public required decimal Amount { get; init; }

    public required string CurrencyCode { get; init; }

    public required string StatusUrl { get; init; }

    public required string BookAgainUrl { get; init; }
}
