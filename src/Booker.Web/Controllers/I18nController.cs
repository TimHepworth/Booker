using System.Globalization;
using Booker.Application.Tenancy;
using Booker.Web.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Booker.Web.Controllers;

/// <summary>
/// Structured translations for JavaScript (spec §20): every RESX key starting with "Js.", for one
/// culture, as JSON. Cached by the browser; the URL carries a version.
/// </summary>
public sealed class I18nController(IStringLocalizerFactory factory, IOptions<TenancyOptions> tenancyOptions) : Controller
{
    [HttpGet("/i18n/{culture}.json")]
    [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Client)]
    public IActionResult Get(string culture)
    {
        if (!tenancyOptions.Value.SupportedCultures.Contains(culture))
        {
            return NotFound();
        }

        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            var localizer = factory.Create(typeof(SharedResource));
            var strings = localizer.GetAllStrings(includeParentCultures: true)
                .Where(s => s.Name.StartsWith("Js.", StringComparison.Ordinal))
                .GroupBy(s => s.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key[3..], g => g.First().Value, StringComparer.Ordinal);
            return Json(strings);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
