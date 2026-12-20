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
}

public sealed class DashboardViewModel
{
    public required TenantMembership Membership { get; init; }

    public required string UserDisplayName { get; init; }
}
