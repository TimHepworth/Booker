using Booker.Application.Abstractions;
using Booker.Application.Configuration;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddBookerApplication(this IServiceCollection services)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantRegistrationService>();
        services.AddScoped<BusinessSwitchService>();

        // Templates and configuration (Phase 2). Subscription entitlements replace the filter in Phase 9.
        services.AddSingleton<TemplateValidator>();
        services.AddSingleton<ICapabilityFilter, AllowAllCapabilitiesFilter>();
        services.AddScoped<TemplateCatalog>();
        services.AddScoped<TemplateImporter>();
        services.AddScoped<ConfigurationResolver>();
        services.AddScoped<TenantConfigurationService>();
        services.AddScoped<TerminologyService>();
        return services;
    }
}
