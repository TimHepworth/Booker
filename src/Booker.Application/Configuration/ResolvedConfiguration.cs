using System.Text.Json;
using System.Text.Json.Nodes;
using Booker.Application.Templates;
using Booker.Domain.Configuration;

namespace Booker.Application.Configuration;

/// <summary>An enabled capability with its effective parameters (declared, overridden, then catalogue defaults).</summary>
public sealed record ResolvedCapability(string Code, IReadOnlyDictionary<string, JsonNode?> Parameters)
{
    public T? Parameter<T>(string name) =>
        Parameters.TryGetValue(name, out var node) && node is not null ? node.Deserialize<T>() : default;
}

/// <summary>
/// The configuration a business runs with (ARCHITECTURE §8): its pinned template version, the business's
/// overrides and the capability defaults. Generic code reads capabilities and terms from here and never
/// checks a template, category or industry code.
/// </summary>
public sealed class ResolvedConfiguration(
    int tenantId,
    short? industryId,
    string? industryCode,
    TemplateSnapshot template,
    DiarySettings diary,
    BookingRules bookingRules,
    IReadOnlyDictionary<string, ResolvedCapability> capabilities,
    IReadOnlyDictionary<string, string> appliedOverrides,
    TerminologySet tenantTerminology,
    TerminologySet industryTerminology)
{
    public int TenantId { get; } = tenantId;

    public short? IndustryId { get; } = industryId;

    public string? IndustryCode { get; } = industryCode;

    public TemplateSnapshot Template { get; } = template;

    public DiarySettings Diary { get; } = diary;

    public BookingRules BookingRules { get; } = bookingRules;

    /// <summary>Enabled capabilities only, after the subscription filter.</summary>
    public IReadOnlyDictionary<string, ResolvedCapability> Capabilities { get; } = capabilities;

    /// <summary>The business overrides that were applied, by path.</summary>
    public IReadOnlyDictionary<string, string> AppliedOverrides { get; } = appliedOverrides;

    public TerminologySet TenantTerminology { get; } = tenantTerminology;

    public TerminologySet IndustryTerminology { get; } = industryTerminology;

    public bool IsEnabled(string capabilityCode) => Capabilities.ContainsKey(capabilityCode);

    public ResolvedCapability? Capability(string capabilityCode) => Capabilities.GetValueOrDefault(capabilityCode);
}

/// <summary>
/// Removes capabilities the business's subscription does not include (<c>Entitlements.EntitlementCapabilityFilter</c>).
/// </summary>
public interface ICapabilityFilter
{
    ValueTask<IReadOnlyDictionary<string, ResolvedCapability>> FilterAsync(
        int tenantId, IReadOnlyDictionary<string, ResolvedCapability> capabilities, CancellationToken cancellationToken = default);
}

/// <summary>Allows every capability: for tools and tests that run without subscriptions.</summary>
public sealed class AllowAllCapabilitiesFilter : ICapabilityFilter
{
    public ValueTask<IReadOnlyDictionary<string, ResolvedCapability>> FilterAsync(
        int tenantId, IReadOnlyDictionary<string, ResolvedCapability> capabilities, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(capabilities);
}
