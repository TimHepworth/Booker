using System.Globalization;
using Booker.Application.Tenancy;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;

namespace Booker.Web.Localization;

public static class LocalizationSetup
{
    public static IServiceCollection AddBookerLocalization(this IServiceCollection services, IConfiguration configuration)
    {
        var cultures = configuration.GetSection("Localization:SupportedCultures").Get<string[]>() ?? [.. TenancyOptions.DefaultSupportedCultures];

        services.Configure<TenancyOptions>(o =>
        {
            o.SupportedCultures.Clear();
            foreach (var culture in cultures)
            {
                o.SupportedCultures.Add(culture);
            }
        });

        services.AddLocalization(o => o.ResourcesPath = "Resources");
        services.Configure<RequestLocalizationOptions>(o =>
        {
            var supported = cultures.Select(c => new CultureInfo(c)).ToList();
            o.DefaultRequestCulture = new RequestCulture(cultures[0]);
            o.SupportedCultures = supported;
            o.SupportedUICultures = supported;
            o.FallBackToParentCultures = true;
            o.FallBackToParentUICultures = true;
            o.RequestCultureProviders =
            [
                new UserPreferenceRequestCultureProvider(),
                new CookieRequestCultureProvider(),
                new AcceptLanguageHeaderRequestCultureProvider(),
            ];
        });
        return services;
    }

    public static IReadOnlyList<string> SupportedCultures(this IOptions<TenancyOptions> options) =>
        options.Value.SupportedCultures.ToList();
}
