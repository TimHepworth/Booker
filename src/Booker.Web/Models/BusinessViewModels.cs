using System.ComponentModel.DataAnnotations;
using Booker.Domain.Tenancy;

namespace Booker.Web.Models;

public sealed class NewBusinessViewModel
{
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, MinimumLength = 2, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.BusinessName")]
    public string BusinessName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.TimeZone")]
    public string TimeZoneId { get; set; } = Infrastructure.TimeZoneChoices.Default;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.Currency")]
    public string CurrencyCode { get; set; } = Currencies.Gbp;
}

public sealed class BusinessListViewModel
{
    public IReadOnlyList<BusinessSummary> Businesses { get; init; } = [];

    public int? ActiveTenantId { get; init; }
}

public sealed class BusinessSettingsViewModel
{
    [Required(ErrorMessage = "Validation.Required")]
    [StringLength(200, MinimumLength = 2, ErrorMessage = "Validation.Length")]
    [Display(Name = "Field.BusinessName")]
    public string DisplayName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.TimeZone")]
    public string TimeZoneId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.DefaultLanguage")]
    public string DefaultCulture { get; set; } = string.Empty;

    [Required(ErrorMessage = "Validation.Required")]
    [Display(Name = "Field.Currency")]
    public string CurrencyCode { get; set; } = string.Empty;

    /// <summary>Base64 row version for optimistic concurrency.</summary>
    [Required]
    public string RowVersion { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    /// <summary>Industries a business can choose, grouped by category, with localised names. Display only.</summary>
    public IReadOnlyList<IndustryGroup> IndustryGroups { get; set; } = [];

    public short? CurrentIndustryId { get; set; }

    public string? CurrentIndustryName { get; set; }
}

public sealed record IndustryGroup(string CategoryName, IReadOnlyList<IndustryChoice> Industries);

public sealed record IndustryChoice(short IndustryId, string Name);

/// <summary>The business's diary setup on the dashboard: industry, template and resolved terms.</summary>
public sealed record DiarySetupSummary(string IndustryName, string TemplateName, IReadOnlyList<(string Key, string Plural)> Terms);

public sealed class DashboardViewModel
{
    public required TenantMembership Membership { get; init; }

    public required string UserDisplayName { get; init; }

    /// <summary>Null until the business chooses an industry.</summary>
    public DiarySetupSummary? DiarySetup { get; init; }

    public bool CanManageBusiness { get; init; }

    /// <summary>Usage of the plan's limits, for those who manage the business.</summary>
    public Booker.Application.Entitlements.UsageSummary? Usage { get; init; }

    public Booker.Application.Entitlements.EntitlementSet? Entitlements { get; init; }

    /// <summary>The SMS low-balance warning (spec §28), for those who buy SMS credits.</summary>
    public Booker.Application.Notifications.SmsLowBalanceWarning? SmsWarning { get; init; }

    /// <summary>Today's figures and lists (spec §33), for those who can see appointments; null otherwise.</summary>
    public Booker.Application.Dashboard.DashboardSummary? Summary { get; init; }

    /// <summary>Whether the business's template allocates staff (the staff-today panel and utilisation).</summary>
    public bool UsesStaff { get; init; }

    /// <summary>Whether the user may confirm pending appointments from the dashboard.</summary>
    public bool CanManageAppointments { get; init; }

    /// <summary>The SMS balance, for those who buy SMS credits.</summary>
    public int? SmsCredits { get; init; }

    /// <summary>Converts a UTC time to the business's local time for display.</summary>
    public DateTime Local(DateTime utc) => Booker.Domain.Management.ManagementRules.ToLocal(utc, Membership.TimeZoneId);

    /// <summary>Onboarding progress; the dashboard offers to continue until the wizard is finished.</summary>
    public Booker.Application.Management.OnboardingState? Onboarding { get; init; }
}

/// <summary>One category on the public industries page.</summary>
public sealed record CatalogueCategory(
    string Anchor, string Name, string? Description, IReadOnlyList<string> Industries, IReadOnlyList<string> CapabilityCodes, IReadOnlyList<string> Terms);
