using Booker.Application.Abstractions;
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
        return services;
    }
}
