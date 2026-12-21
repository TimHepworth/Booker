using System.Globalization;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Booker.Web.Models;
using Microsoft.Extensions.Options;

namespace Booker.Web.Configuration;

/// <summary>
/// The public industry catalogue (/industries): every category with a published template, its industries, the
/// capabilities its template switches on and the words its diary uses. Read from the catalogue and the templates
/// alone, so a new industry or template appears here without any change to this code.
/// </summary>
public sealed class IndustryCatalogueReader(TemplateCatalog catalog, IOptions<TenancyOptions> tenancy)
{
    private static readonly string[] SampleTerms = ["Term.Appointment", "Term.Customer", "Term.Staff"];

    private static string Culture => CultureInfo.CurrentUICulture.Name;

    private string DefaultCulture => tenancy.Value.DefaultCulture;

    public async Task<IReadOnlyList<CatalogueCategory>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var categories = await catalog.ListCategoriesAsync(cancellationToken).ConfigureAwait(false);
        var industries = await catalog.ListIndustriesAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<CatalogueCategory>();
        foreach (var category in categories.OrderBy(c => c.SortOrder))
        {
            var available = industries.Where(i => i.IsAvailable && i.CategoryCode == category.Code).OrderBy(i => i.SortOrder).ToList();
            if (available.Count == 0)
            {
                continue;
            }

            var names = new List<string>();
            foreach (var industry in available)
            {
                names.Add(await TextAsync($"Industry.{industry.Code}.Name", cancellationToken).ConfigureAwait(false) ?? industry.Code);
            }

            // Industries of a category normally share one template; the first one's version speaks for the category.
            var template = await catalog.GetVersionAsync(available[0].CurrentTemplateVersionId!.Value, cancellationToken).ConfigureAwait(false);
            var enabled = template?.Capabilities.Where(c => c.IsEnabled).Select(c => c.Code).ToHashSet(StringComparer.Ordinal) ?? [];
            var features = CapabilityCatalog.All.Select(d => d.Code).Where(enabled.Contains).ToList();
            var terms = template is null
                ? []
                : SampleTerms.Select(k => template.Terminology.Find(Culture, k) ?? template.Terminology.Find(DefaultCulture, k))
                    .Where(t => t is not null).Select(t => t!.Plural).ToList();

            result.Add(new CatalogueCategory(
                "industry-" + category.Code.ToLowerInvariant(),
                await TextAsync($"Category.{category.Code}.Name", cancellationToken).ConfigureAwait(false) ?? category.Code,
                await TextAsync($"Category.{category.Code}.Description", cancellationToken).ConfigureAwait(false),
                names,
                features,
                terms));
        }

        return result;
    }

    private Task<string?> TextAsync(string key, CancellationToken cancellationToken) =>
        catalog.PlatformTextAsync(key, Culture, DefaultCulture, cancellationToken);
}
