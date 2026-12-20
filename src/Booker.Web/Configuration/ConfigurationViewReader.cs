using System.Globalization;
using Booker.Application.Configuration;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Domain.Configuration;
using Booker.Web.Models;
using Microsoft.Extensions.Options;

namespace Booker.Web.Configuration;

/// <summary>Builds localised display data for industries and the business's diary setup. Generic: no industry codes.</summary>
public sealed class ConfigurationViewReader(TemplateCatalog catalog, CurrentConfiguration current, IOptions<TenancyOptions> tenancy)
{
    private static string Culture => CultureInfo.CurrentUICulture.Name;

    private string DefaultCulture => tenancy.Value.DefaultCulture;

    public async Task<IReadOnlyList<IndustryGroup>> IndustryGroupsAsync(CancellationToken cancellationToken = default)
    {
        var categories = await catalog.ListCategoriesAsync(cancellationToken).ConfigureAwait(false);
        var industries = await catalog.ListIndustriesAsync(cancellationToken).ConfigureAwait(false);
        var groups = new List<IndustryGroup>();
        foreach (var category in categories.OrderBy(c => c.SortOrder))
        {
            var choices = new List<IndustryChoice>();
            foreach (var industry in industries.Where(i => i.IsAvailable && i.CategoryCode == category.Code).OrderBy(i => i.SortOrder))
            {
                choices.Add(new IndustryChoice(industry.IndustryId, await IndustryNameAsync(industry.Code, cancellationToken).ConfigureAwait(false)));
            }

            if (choices.Count > 0)
            {
                var name = await catalog.PlatformTextAsync($"Category.{category.Code}.Name", Culture, DefaultCulture, cancellationToken).ConfigureAwait(false);
                groups.Add(new IndustryGroup(name ?? category.Code, choices));
            }
        }

        return groups;
    }

    public async Task<string> IndustryNameAsync(string industryCode, CancellationToken cancellationToken = default) =>
        await catalog.PlatformTextAsync($"Industry.{industryCode}.Name", Culture, DefaultCulture, cancellationToken).ConfigureAwait(false)
        ?? industryCode;

    public async Task<DiarySetupSummary?> DiarySetupAsync(CancellationToken cancellationToken = default)
    {
        var configuration = await current.GetAsync(cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            return null;
        }

        var industryName = configuration.IndustryCode is null ? string.Empty : await IndustryNameAsync(configuration.IndustryCode, cancellationToken).ConfigureAwait(false);
        var templateName = configuration.Template.Translate(Culture, "Template.Name")
                           ?? configuration.Template.Translate(DefaultCulture, "Template.Name")
                           ?? configuration.Template.TemplateCode;
        var terms = new List<(string, string)>();
        foreach (var key in ConfigurationConstants.AlwaysRequiredTerms)
        {
            terms.Add((key, await current.TermAsync(key, plural: true, cancellationToken).ConfigureAwait(false)));
        }

        return new DiarySetupSummary(industryName, templateName, terms);
    }
}
