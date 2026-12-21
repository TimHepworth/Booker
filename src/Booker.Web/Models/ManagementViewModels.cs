using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Domain.Configuration;
using Booker.Domain.Management;

namespace Booker.Web.Models;

// ---------------------------------------------------------------- Shared editors

/// <summary>One day of the weekly hours editor: one working period and, where allowed, one break.</summary>
public sealed class DayHoursInput
{
    public int DayOfWeek { get; set; }

    public bool IsOpen { get; set; }

    public TimeOnly? Start { get; set; }

    public TimeOnly? End { get; set; }

    public TimeOnly? BreakStart { get; set; }

    public TimeOnly? BreakEnd { get; set; }
}

/// <summary>The weekly hours editor (opening hours, working hours and breaks, resource availability).</summary>
public sealed class WeekInput
{
    public List<DayHoursInput> Days { get; set; } = [];

    public static WeekInput From(IEnumerable<WeeklyInterval> intervals)
    {
        var list = intervals.ToList();
        var week = new WeekInput();
        for (var day = 1; day <= 7; day++)
        {
            var working = list.Where(i => i.DayOfWeek == day && i.Kind == IntervalKind.Working).OrderBy(i => i.Start).ToList();
            var rest = list.FirstOrDefault(i => i.DayOfWeek == day && i.Kind == IntervalKind.Break);
            var input = new DayHoursInput { DayOfWeek = day, IsOpen = working.Count > 0 };
            if (working.Count > 0)
            {
                input.Start = working[0].Start;
                input.End = working[^1].End;
            }

            // Two working periods with a gap read as one period with a break.
            if (rest is not null)
            {
                (input.BreakStart, input.BreakEnd) = (rest.Start, rest.End);
            }
            else if (working.Count == 2)
            {
                (input.BreakStart, input.BreakEnd) = (working[0].End, working[1].Start);
            }

            week.Days.Add(input);
        }

        return week;
    }

    /// <summary>The intervals entered. Incomplete or reversed times are reported, not dropped.</summary>
    public (IReadOnlyList<WeeklyInterval> Intervals, bool Complete) ToIntervals(bool allowBreaks)
    {
        var intervals = new List<WeeklyInterval>();
        var complete = true;
        foreach (var day in Days.Where(d => d.IsOpen && d.DayOfWeek is >= 1 and <= 7))
        {
            if (day.Start is not { } start || day.End is not { } end)
            {
                complete = false;
                continue;
            }

            intervals.Add(new WeeklyInterval(day.DayOfWeek, start, end));
            if (allowBreaks && day.BreakStart is { } breakStart && day.BreakEnd is { } breakEnd)
            {
                intervals.Add(new WeeklyInterval(day.DayOfWeek, breakStart, breakEnd, IntervalKind.Break));
            }
            else if (allowBreaks && (day.BreakStart is null) != (day.BreakEnd is null))
            {
                complete = false;
            }
        }

        return (intervals, complete);
    }

    public static string DayName(int isoDay) =>
        CultureInfo.CurrentCulture.TextInfo.ToTitleCase(CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)(isoDay % 7)));
}

/// <summary>The weekly hours partial's model.</summary>
public sealed record WeekEditorModel(string Prefix, WeekInput Week, bool AllowBreaks);

/// <summary>A business's custom fields for one record, rendered generically from their definitions.</summary>
public sealed class CustomFieldsModel
{
    public IReadOnlyList<CustomFieldDefinition> Definitions { get; init; } = [];

    /// <summary>Entered values by field key, as text (dates yyyy-MM-dd, numbers invariant, booleans true/false).</summary>
    public Dictionary<string, string?> Values { get; init; } = new(StringComparer.Ordinal);

    public string Culture { get; init; } = CultureInfo.CurrentUICulture.Name;

    public string FallbackCulture { get; init; } = "en-GB";

    /// <summary>Prefix for element ids, so several records' fields can share a page.</summary>
    public string IdPrefix { get; init; } = "field_";

    /// <summary>Form name of the values dictionary: Form.Fields on the main record forms, Fields on small forms.</summary>
    public string NamePrefix { get; init; } = "Form.Fields";

    public static Dictionary<string, string?> FromValues(IEnumerable<CustomFieldValue> values) =>
        values.Where(v => v.FieldKey is not null).ToDictionary(v => v.FieldKey!, v => (string?)(
            v.Text ?? v.OptionKey ?? v.Number?.ToString(CultureInfo.InvariantCulture) ?? v.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? (v.Flag is { } flag ? (flag ? "true" : "false") : null)), StringComparer.Ordinal);
}

// ---------------------------------------------------------------- Locations

public sealed class LocationForm
{
    public int? LocationId { get; set; }

    public string? RowVersion { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Name")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.TimeZone")]
    public string TimeZoneId { get; set; } = Infrastructure.TimeZoneChoices.Default;

    [StringLength(40, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Phone")]
    public string? Phone { get; set; }

    public AddressInput Address { get; set; } = new();

    [Display(Name = "Field.Active")]
    public bool IsActive { get; set; } = true;

    [Range(0, 999, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.SortOrder")]
    public int SortOrder { get; set; }
}

public sealed class AddressInput
{
    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.AddressLine1")]
    public string? Line1 { get; set; }

    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.AddressLine2")]
    public string? Line2 { get; set; }

    [StringLength(100, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.City")]
    public string? City { get; set; }

    [StringLength(100, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Region")]
    public string? Region { get; set; }

    [StringLength(20, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.PostalCode")]
    public string? PostalCode { get; set; }

    [RegularExpression("^[A-Za-z]{2}$", ErrorMessage = "Validation.CountryCode")]
    [Display(Name = "Field.CountryCode")]
    public string? CountryCode { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Line1);

    public PostalAddress? ToAddress() => IsEmpty ? null : new PostalAddress(Line1!, Line2, City ?? string.Empty, Region, PostalCode, CountryCode ?? string.Empty);

    public static AddressInput From(PostalAddress? address) => address is null ? new AddressInput() : new AddressInput
    {
        Line1 = address.Line1, Line2 = address.Line2, City = address.City, Region = address.Region,
        PostalCode = address.PostalCode, CountryCode = address.CountryCode,
    };
}

public sealed class LocationPageModel
{
    public LocationForm Form { get; set; } = new();

    public WeekInput Hours { get; set; } = new();

    public IReadOnlyList<LocationClosure> Closures { get; set; } = [];
}

// ---------------------------------------------------------------- Staff

public sealed class StaffForm
{
    public int? StaffId { get; set; }

    public string? RowVersion { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Name")]
    public string DisplayName { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Validation.Email")]
    [StringLength(256, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Email")]
    public string? Email { get; set; }

    [StringLength(40, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Phone")]
    public string? Phone { get; set; }

    [Display(Name = "Field.Colour")]
    public string ColourKey { get; set; } = "blue";

    [Display(Name = "Field.Bookable")]
    public bool IsBookable { get; set; } = true;

    [Display(Name = "Field.Active")]
    public bool IsActive { get; set; } = true;

    [Range(0, 999, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.SortOrder")]
    public int SortOrder { get; set; }

    [Display(Name = "Field.LinkedUser")]
    public long? UserId { get; set; }

    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);
}

public sealed record UserChoice(long UserId, string DisplayName);

public sealed class TimeOffForm
{
    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.StartDate")]
    public DateOnly? StartDate { get; set; }

    [Display(Name = "Field.StartTime")]
    public TimeOnly? StartTime { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.EndDate")]
    public DateOnly? EndDate { get; set; }

    [Display(Name = "Field.EndTime")]
    public TimeOnly? EndTime { get; set; }

    [Display(Name = "Field.TimeOffKind")]
    public TimeOffKind Kind { get; set; } = TimeOffKind.Holiday;

    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Note")]
    public string? Note { get; set; }

    /// <summary>Whole days run from the start of the first day to the end of the last (local time).</summary>
    public (DateTime StartLocal, DateTime EndLocal)? ToLocalRange()
    {
        if (StartDate is not { } startDate || EndDate is not { } endDate)
        {
            return null;
        }

        var start = startDate.ToDateTime(StartTime ?? TimeOnly.MinValue);
        var end = EndTime is { } endTime ? endDate.ToDateTime(endTime) : endDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return end > start ? (start, end) : null;
    }
}

public sealed class StaffPageModel
{
    public StaffForm Form { get; set; } = new();

    public WeekInput Hours { get; set; } = new();

    public IReadOnlyList<StaffTimeOff> TimeOff { get; set; } = [];

    public string TimeZoneId { get; set; } = string.Empty;

    public IReadOnlyList<Service> Services { get; set; } = [];

    public IReadOnlyList<int> ServiceIds { get; set; } = [];

    public IReadOnlyList<Location> Locations { get; set; } = [];

    public IReadOnlyList<int> LocationIds { get; set; } = [];

    public IReadOnlyList<UserChoice> Users { get; set; } = [];

    public IReadOnlyList<CustomFieldDefinition> FieldDefinitions { get; set; } = [];

    /// <summary>
    /// The empty time-off form shown beside the staff form. It is posted and checked on its own route, so it is not
    /// validated when the staff form is saved (it was, which refused every save with "Enter From").
    /// </summary>
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever]
    public TimeOffForm NewTimeOff { get; set; } = new();
}

// ---------------------------------------------------------------- Services

public sealed class ServiceForm
{
    public int? ServiceId { get; set; }

    public string? RowVersion { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(2000, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Description")]
    public string? Description { get; set; }

    [Display(Name = "Field.Category")]
    public int? ServiceCategoryId { get; set; }

    [Range(5, 1440, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.Duration")]
    public int DurationMinutes { get; set; } = 30;

    [Display(Name = "Field.PricingMode")]
    public PricingMode PricingMode { get; set; } = PricingMode.Fixed;

    [Range(0, 1_000_000, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.Price")]
    public decimal? PriceAmount { get; set; }

    [Range(0, 240, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.Preparation")]
    public int PreparationMinutes { get; set; }

    [Range(0, 240, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.Cleanup")]
    public int CleanupMinutes { get; set; }

    [Range(1, 1000, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.Capacity")]
    public int Capacity { get; set; } = 1;

    [Display(Name = "Field.Colour")]
    public string ColourKey { get; set; } = "blue";

    [Display(Name = "Field.OnlineBookable")]
    public bool IsOnlineBookable { get; set; } = true;

    [Display(Name = "Field.Active")]
    public bool IsActive { get; set; } = true;

    [Range(0, 999, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.SortOrder")]
    public int SortOrder { get; set; }

    /// <summary>Whether a member of staff is needed (the business allocates staff).</summary>
    [Display(Name = "Field.NeedsStaff")]
    public bool NeedsStaff { get; set; } = true;

    /// <summary>Resource types needed, one of each.</summary>
    public List<int> ResourceTypeIds { get; set; } = [];

    public List<int> StaffIds { get; set; } = [];

    public string? SourceServiceKey { get; set; }

    public ServiceInput ToInput(IReadOnlyList<ServiceRequirement> requirements) => new(
        ServiceCategoryId, Name, Description, DurationMinutes, PricingMode, PricingMode == PricingMode.Free ? null : PriceAmount,
        PreparationMinutes, CleanupMinutes, Capacity, ColourKey, IsOnlineBookable, SortOrder, requirements, SourceServiceKey, IsActive);
}

public sealed class ServicePageModel
{
    public ServiceForm Form { get; set; } = new();

    public ManagementFeatures Features { get; set; } = null!;

    public IReadOnlyList<ServiceCategory> Categories { get; set; } = [];

    public IReadOnlyList<ResourceType> ResourceTypes { get; set; } = [];

    public IReadOnlyList<StaffMember> Staff { get; set; } = [];

    public string CurrencyCode { get; set; } = string.Empty;
}

public sealed class ServiceListModel
{
    public IReadOnlyList<Service> Services { get; set; } = [];

    public IReadOnlyList<ServiceCategory> Categories { get; set; } = [];

    public bool ShowInactive { get; set; }
}

// ---------------------------------------------------------------- Resources

public sealed class ResourceForm
{
    public int? ResourceId { get; set; }

    public string? RowVersion { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Name")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.ResourceType")]
    public int? ResourceTypeId { get; set; }

    [Display(Name = "Field.Location")]
    public int? LocationId { get; set; }

    [Range(1, 1000, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.Capacity")]
    public int Capacity { get; set; } = 1;

    [Display(Name = "Field.Colour")]
    public string ColourKey { get; set; } = "teal";

    [Display(Name = "Field.Bookable")]
    public bool IsBookable { get; set; } = true;

    [Display(Name = "Field.Active")]
    public bool IsActive { get; set; } = true;

    [Range(0, 999, ErrorMessage = "Validation.Range")]
    [Display(Name = "Field.SortOrder")]
    public int SortOrder { get; set; }

    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);
}

public sealed class ClosureForm
{
    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.StartDate")]
    public DateOnly? StartDate { get; set; }

    [Display(Name = "Field.StartTime")]
    public TimeOnly? StartTime { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.EndDate")]
    public DateOnly? EndDate { get; set; }

    [Display(Name = "Field.EndTime")]
    public TimeOnly? EndTime { get; set; }

    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Reason")]
    public string? Reason { get; set; }
}

public sealed class ResourcePageModel
{
    public ResourceForm Form { get; set; } = new();

    public WeekInput Availability { get; set; } = new();

    public IReadOnlyList<ResourceClosure> Closures { get; set; } = [];

    public IReadOnlyList<ResourceType> Types { get; set; } = [];

    public IReadOnlyList<Location> Locations { get; set; } = [];

    public IReadOnlyList<CustomFieldDefinition> FieldDefinitions { get; set; } = [];

    public string TimeZoneId { get; set; } = string.Empty;
}

public sealed class ResourceListModel
{
    public IReadOnlyList<Resource> Resources { get; set; } = [];

    public IReadOnlyList<ResourceType> Types { get; set; } = [];

    public bool ShowInactive { get; set; }
}

// ---------------------------------------------------------------- Customers

public sealed class CustomerForm
{
    public long? CustomerId { get; set; }

    public string? RowVersion { get; set; }

    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Name")]
    public string DisplayName { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.GivenName")]
    public string? GivenName { get; set; }

    [StringLength(100, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.FamilyName")]
    public string? FamilyName { get; set; }

    [EmailAddress(ErrorMessage = "Validation.Email")]
    [StringLength(256, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Email")]
    public string? Email { get; set; }

    [StringLength(40, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.Phone")]
    public string? Phone { get; set; }

    [Display(Name = "Field.PreferredLanguage")]
    public string? PreferredCulture { get; set; }

    [Display(Name = "Field.SmsReminders")]
    public bool SmsReminders { get; set; } = true;

    [Display(Name = "Field.EmailReminders")]
    public bool EmailReminders { get; set; } = true;

    public AddressInput Address { get; set; } = new();

    public Dictionary<string, string?> Fields { get; set; } = new(StringComparer.Ordinal);

    public CustomerInput ToInput(bool usesAddress) => new(
        DisplayName, GivenName, FamilyName, Email, Phone, PreferredCulture, SmsReminders, EmailReminders,
        usesAddress ? Address.ToAddress() : null);
}

public sealed class CustomerListModel
{
    public PagedResult<CustomerSummary> Page { get; set; } = new([], 0, 1, 25);

    public string? Search { get; set; }

    public bool IncludeArchived { get; set; }

    public bool CanManage { get; set; }
}

public sealed class CustomerPageModel
{
    /// <summary>Prepaid session packages; null when the business doesn't sell them.</summary>
    public CustomerPackagesModel? Packages { get; set; }

    public CustomerForm Form { get; set; } = new();

    public CustomerDetails? Details { get; set; }

    public IReadOnlyList<HistoryEntry> History { get; set; } = [];

    public ManagementFeatures? Features { get; set; }

    public IReadOnlyList<CustomFieldDefinition> FieldDefinitions { get; set; } = [];

    public IReadOnlyList<CustomFieldDefinition> RecipientFieldDefinitions { get; set; } = [];

    public IReadOnlyDictionary<long, Dictionary<string, string?>> RecipientValues { get; set; } = new Dictionary<long, Dictionary<string, string?>>();

    public IReadOnlyList<string> Cultures { get; set; } = [];

    public bool CanManage { get; set; }
}

// ---------------------------------------------------------------- Onboarding

public sealed class OnboardingModel
{
    public int Step { get; set; }

    public int StoredStep { get; set; }

    public OnboardingState State { get; set; } = null!;

    public IReadOnlyList<IndustryGroup> IndustryGroups { get; set; } = [];

    public short? IndustryId { get; set; }

    public DiarySetupSummary? Setup { get; set; }

    public ManagementFeatures? Features { get; set; }

    public WeekInput Hours { get; set; } = new();

    public IReadOnlyList<StaffMember> Staff { get; set; } = [];

    public List<OnboardingServiceRow> Services { get; set; } = [];

    public IReadOnlyList<Service> ExistingServices { get; set; } = [];

    public IReadOnlyList<OnboardingRule> Rules { get; set; } = [];

    /// <summary>Resource types the template needs, when the business has no resources yet.</summary>
    public IReadOnlyList<ResourceType> ResourceTypes { get; set; } = [];

    public string CurrencyCode { get; set; } = string.Empty;
}

/// <summary>A template default service offered in the wizard.</summary>
public sealed class OnboardingServiceRow
{
    public string Key { get; set; } = string.Empty;

    public bool Include { get; set; } = true;

    [StringLength(200, ErrorMessage = "Validation.Length")]
    public string Name { get; set; } = string.Empty;

    [Range(5, 1440, ErrorMessage = "Validation.Range")]
    public int DurationMinutes { get; set; }

    public PricingMode PricingMode { get; set; }

    [Range(0, 1_000_000, ErrorMessage = "Validation.Range")]
    public decimal? Price { get; set; }
}

/// <summary>A booking rule the template lets the business change.</summary>
public sealed record OnboardingRule(string Path, string LabelKey, int Value, int Minimum, int Maximum);

/// <summary>The closures card: a list with remove buttons and an add form.</summary>
public sealed record ClosuresModel(string PostUrl, bool WholeDays, IReadOnlyList<ClosureRow> Rows);

public sealed record ClosureRow(long Id, string Start, string End, string? Reason);
