using Booker.Application.Configuration;
using Booker.Application.Tenancy;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Builds the engine's configuration from the business's resolved configuration (template, overrides and the
/// subscription filter, which is applied before the engine sees anything) and its time zone and currency.
/// </summary>
public sealed class BookingConfigurationProvider(ConfigurationResolver resolver, ITenantRepository tenants) : IBookingConfigurationProvider
{
    public async Task<BookingConfiguration> GetAsync(int tenantId, CancellationToken cancellationToken = default)
    {
        var tenant = await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException();
        var resolved = await resolver.ResolveAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return resolved is null
            ? BookingConfiguration.Basic(tenant.TimeZoneId, tenant.CurrencyCode)
            : BookingConfiguration.From(resolved, tenant.TimeZoneId, tenant.CurrencyCode);
    }
}
