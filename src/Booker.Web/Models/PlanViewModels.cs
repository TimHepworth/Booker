using System.Globalization;
using Booker.Application.Entitlements;

namespace Booker.Web.Models;

public sealed class PlanPageViewModel
{
    public required EntitlementSet Entitlements { get; init; }

    public required UsageSummary Usage { get; init; }

    public required IReadOnlyList<PricingPlan> Plans { get; init; }

    /// <summary>The features shown on the page, in pricing order, with whether this business has them.</summary>
    public IReadOnlyList<EntitlementValue> BooleanFeatures =>
        [.. Entitlements.Features.Values.Where(f => !f.IsLimit)];

    /// <summary>The lowest public plan that includes a feature this business does not have, for the upgrade hint.</summary>
    public string? PlanWith(string featureKey) =>
        Plans.FirstOrDefault(p => p.Features.Any(f => f.FeatureKey == featureKey && f.Enabled))?.Code;
}

public sealed class PricingPageViewModel
{
    public required IReadOnlyList<PricingPlan> Plans { get; init; }

    /// <summary>Month or Year.</summary>
    public required string Interval { get; init; }

    public required string CurrencyCode { get; init; }

    /// <summary>Every feature shown on pricing, in order, with its value per plan.</summary>
    public IReadOnlyList<string> FeatureKeys =>
        [.. Plans.SelectMany(p => p.Features).Select(f => f.FeatureKey).Distinct(StringComparer.Ordinal)];

    public PricingPrice? Price(PricingPlan plan, string interval) =>
        plan.Prices.FirstOrDefault(p => p.CurrencyCode == CurrencyCode && p.BillingInterval == interval);

    public static string IntervalQuery(string interval) => interval == "Year" ? "?interval=year" : "?interval=month";

    public static string Number(int value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
