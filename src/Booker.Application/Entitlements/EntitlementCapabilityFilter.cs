using Booker.Application.Configuration;
using Booker.Application.Templates;
using Microsoft.Extensions.Caching.Memory;

namespace Booker.Application.Entitlements;

/// <summary>
/// Switches off the capabilities a business's subscription does not include, before the booking engine sees its
/// configuration (ARCHITECTURE §9.3). Which features a capability needs is data
/// (<c>KB_CapabilityFeatureRequirements</c>), so the engine only ever sees "recurrence off", never a plan.
/// </summary>
public sealed class EntitlementCapabilityFilter(ISubscriptionEntitlementService entitlements, IReferenceDataRepository referenceData, IMemoryCache cache)
    : ICapabilityFilter
{
    private const string RequirementsCacheKey = "kb:capability-feature-requirements";
    private const string ResourceAllocation = "ResourceAllocation";
    private const string StaffAllocation = "StaffAllocation";

    public async ValueTask<IReadOnlyDictionary<string, ResolvedCapability>> FilterAsync(
        int tenantId, IReadOnlyDictionary<string, ResolvedCapability> capabilities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        var set = await entitlements.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var requirements = await RequirementsAsync(cancellationToken).ConfigureAwait(false);
        return Filter(set, requirements, capabilities);
    }

    /// <summary>The rule itself, without I/O (unit tested).</summary>
    public static IReadOnlyDictionary<string, ResolvedCapability> Filter(
        EntitlementSet set, IReadOnlyDictionary<string, IReadOnlyList<string>> requirements, IReadOnlyDictionary<string, ResolvedCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(capabilities);
        var result = new Dictionary<string, ResolvedCapability>(StringComparer.Ordinal);
        foreach (var (code, capability) in capabilities)
        {
            var missing = requirements.TryGetValue(code, out var features) ? features.Where(f => !set.IsEnabled(f)).ToList() : [];
            if (missing.Count == 0 || (code == ResourceAllocation && missing is [FeatureKeys.ResourceScheduling] && ResourceIsTheOnlyColumn(capabilities)))
            {
                result[code] = capability;
            }
        }

        return result;
    }

    /// <summary>
    /// PRICING §3 (ADR-029): without resource scheduling a business may still book one resource as its diary column,
    /// mirroring its one staff member, but not staff and resources together. So resources stay on when staff are not
    /// required for every booking; the number of bookable resources is limited separately.
    /// </summary>
    private static bool ResourceIsTheOnlyColumn(IReadOnlyDictionary<string, ResolvedCapability> capabilities) =>
        !capabilities.TryGetValue(StaffAllocation, out var staff) || staff.Parameter<string>("mode") != "Required";

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> RequirementsAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(RequirementsCacheKey, out IReadOnlyDictionary<string, IReadOnlyList<string>>? cached) && cached is not null)
        {
            return cached;
        }

        var catalogue = await referenceData.ListCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<string, IReadOnlyList<string>> requirements = catalogue.ToDictionary(c => c.Code, c => c.RequiredFeatureKeys, StringComparer.Ordinal);
        cache.Set(RequirementsCacheKey, requirements, TimeSpan.FromMinutes(10));
        return requirements;
    }
}
