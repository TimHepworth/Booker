using System.Text.Json.Nodes;
using Booker.Application.Templates;
using Booker.Domain.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Booker.Application.Configuration;

/// <summary>
/// Builds a business's <see cref="ResolvedConfiguration"/> (ARCHITECTURE §8): pinned template version, then
/// the business's overrides, then capability defaults, then the subscription filter. Results are cached per
/// business for <see cref="CacheLifetime"/> and evicted when this server changes the business's configuration.
/// </summary>
public sealed partial class ConfigurationResolver(
    ITenantConfigurationRepository tenantConfiguration,
    TemplateCatalog catalog,
    ICapabilityFilter capabilityFilter,
    IMemoryCache cache,
    ILogger<ConfigurationResolver> logger)
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);

    public static string CacheKey(int tenantId) => "kb:tenant-configuration:" + tenantId;

    /// <summary>The business's configuration, or null when it has not chosen an industry yet.</summary>
    public async Task<ResolvedConfiguration?> ResolveAsync(int tenantId, CancellationToken cancellationToken = default)
    {
        var key = CacheKey(tenantId);
        if (cache.TryGetValue(key, out ResolvedConfiguration? cached))
        {
            return cached;
        }

        var resolved = await BuildAsync(tenantId, cancellationToken).ConfigureAwait(false);
        cache.Set(key, resolved, CacheLifetime);
        return resolved;
    }

    public void Evict(int tenantId) => cache.Remove(CacheKey(tenantId));

    private async Task<ResolvedConfiguration?> BuildAsync(int tenantId, CancellationToken cancellationToken)
    {
        var data = await tenantConfiguration.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (data.TemplateVersionId is not { } versionId)
        {
            return null;
        }

        var template = await catalog.GetVersionAsync(versionId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Template version {versionId} pinned by business {tenantId} does not exist.");

        // Only paths the pinned version still allows are applied; anything else is ignored and logged.
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, value) in data.Overrides)
        {
            if (template.AllowsOverride(path))
            {
                overrides[path] = value;
            }
            else
            {
                LogOverrideIgnored(logger, tenantId, path);
            }
        }

        var diary = OverrideApplier.ApplySection(template.Diary, "diary", overrides);
        var rules = OverrideApplier.ApplySection(template.BookingRules, "bookingRules", overrides);
        var capabilities = await capabilityFilter.FilterAsync(tenantId, ResolveCapabilities(template, overrides), cancellationToken).ConfigureAwait(false);

        return new ResolvedConfiguration(tenantId, data.IndustryId, data.IndustryCode, template, diary, rules, capabilities, overrides,
            data.TenantTerminology, data.IndustryTerminology);
    }

    /// <summary>Enabled capabilities with effective parameters. Generic: driven by the catalogue, not by capability names.</summary>
    public static IReadOnlyDictionary<string, ResolvedCapability> ResolveCapabilities(TemplateSnapshot template, IReadOnlyDictionary<string, string> overrides)
    {
        ArgumentNullException.ThrowIfNull(template);
        var result = new Dictionary<string, ResolvedCapability>(StringComparer.Ordinal);
        foreach (var capability in template.Capabilities)
        {
            var definition = CapabilityCatalog.Find(capability.Code);
            if (definition is null)
            {
                continue;
            }

            var (enabled, parameters) = OverrideApplier.ApplyCapability(capability, overrides);
            if (!enabled)
            {
                continue;
            }

            var effective = TemplateValidator.EffectiveParameters(definition, parameters);
            if (definition.InactiveWhen is { } inactive
                && effective.TryGetValue(inactive.Parameter, out var node)
                && node is JsonValue value && value.TryGetValue<string>(out var text) && text == inactive.Value)
            {
                continue;
            }

            result[capability.Code] = new ResolvedCapability(capability.Code, effective);
        }

        return result;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Business {TenantId} has an override for {Path}, which its template version does not allow. It is ignored.")]
    private static partial void LogOverrideIgnored(ILogger logger, int tenantId, string path);
}
