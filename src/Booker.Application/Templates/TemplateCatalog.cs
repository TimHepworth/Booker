using Microsoft.Extensions.Caching.Memory;

namespace Booker.Application.Templates;

/// <summary>
/// Cached access to template versions and platform reference data. A published or retired version never
/// changes, so it is cached for the life of the process; drafts are never cached.
/// </summary>
public sealed class TemplateCatalog(ITemplateRepository templates, IReferenceDataRepository referenceData, IMemoryCache cache)
{
    private static readonly TimeSpan ReferenceDataLifetime = TimeSpan.FromMinutes(10);

    public async Task<TemplateSnapshot?> GetVersionAsync(int templateVersionId, CancellationToken cancellationToken = default)
    {
        var key = "kb:template-version:" + templateVersionId;
        if (cache.TryGetValue(key, out TemplateSnapshot? cached))
        {
            return cached;
        }

        var snapshot = await templates.GetAsync(templateVersionId, cancellationToken).ConfigureAwait(false);
        if (snapshot is not null && snapshot.Status != Domain.Configuration.TemplateVersionStatus.Draft)
        {
            cache.Set(key, snapshot, new MemoryCacheEntryOptions { Priority = CacheItemPriority.High });
        }

        return snapshot;
    }

    public Task<IReadOnlyList<Industry>> ListIndustriesAsync(CancellationToken cancellationToken = default) =>
        GetOrLoadAsync("kb:industries", ct => referenceData.ListIndustriesAsync(ct), cancellationToken);

    public Task<IReadOnlyList<BusinessCategory>> ListCategoriesAsync(CancellationToken cancellationToken = default) =>
        GetOrLoadAsync("kb:categories", ct => referenceData.ListCategoriesAsync(ct), cancellationToken);

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> PlatformTextsAsync(CancellationToken cancellationToken = default) =>
        GetOrLoadAsync("kb:platform-texts", ct => referenceData.ListPlatformTranslationsAsync(ct), cancellationToken);

    /// <summary>A platform text (such as an industry name) in <paramref name="culture"/>, then <paramref name="fallbackCulture"/>.</summary>
    public async Task<string?> PlatformTextAsync(string key, string culture, string fallbackCulture, CancellationToken cancellationToken = default)
    {
        var texts = await PlatformTextsAsync(cancellationToken).ConfigureAwait(false);
        return texts.TryGetValue(culture, out var inCulture) && inCulture.TryGetValue(key, out var text) ? text
            : texts.TryGetValue(fallbackCulture, out var inFallback) && inFallback.TryGetValue(key, out var fallback) ? fallback
            : null;
    }

    /// <summary>Forgets the cached industries and categories after a platform administrator changes them.</summary>
    public void EvictReferenceData()
    {
        cache.Remove("kb:industries");
        cache.Remove("kb:categories");
    }

    private async Task<T> GetOrLoadAsync<T>(string key, Func<CancellationToken, Task<T>> load, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(key, out T? cached) && cached is not null)
        {
            return cached;
        }

        var value = await load(cancellationToken).ConfigureAwait(false);
        cache.Set(key, value, ReferenceDataLifetime);
        return value;
    }
}
