using Booker.Application.Management;
using Booker.Domain.Exceptions;

namespace Booker.Application.Booking;

/// <summary>
/// Session packages (capability SessionPackages): a number of sessions of one service sold together and used one
/// place at a time. The balance is kept by the database under a row lock, so concurrent bookings cannot overspend
/// it; cancelling gives the sessions back.
/// </summary>
public sealed class PackageService(
    IBookingConfigurationProvider configurations,
    IServicePackageRepository packages,
    ICustomerPackageRepository customerPackages,
    TimeProvider clock)
{
    public Task<IReadOnlyList<ServicePackage>> ListPackagesAsync(int tenantId, CancellationToken cancellationToken = default) =>
        packages.ListAsync(tenantId, cancellationToken);

    public async Task<int> SavePackageAsync(Actor actor, int? servicePackageId, byte[]? expectedRowVersion, ServicePackageInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await EnabledAsync(actor.TenantId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.Name) || input.SessionCount is < 1 or > 1000 || input.PriceAmount < 0 || input.ValidityDays is < 1 or > 3660)
        {
            throw new DomainValidationException("Packages.Invalid");
        }

        return await packages.SaveAsync(actor, servicePackageId, expectedRowVersion, input, cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> SellAsync(int tenantId, long? actorUserId, long customerId, int servicePackageId, CancellationToken cancellationToken = default)
    {
        await EnabledAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return await customerPackages.SellAsync(tenantId, actorUserId, customerId, servicePackageId, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<CustomerPackage>> ListForCustomerAsync(int tenantId, long customerId, CancellationToken cancellationToken = default) =>
        customerPackages.ListForCustomerAsync(tenantId, customerId, cancellationToken);

    /// <summary>The customer's packages that can pay for a booking of the service now.</summary>
    public async Task<IReadOnlyList<CustomerPackage>> UsableAsync(int tenantId, long customerId, int serviceId, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return [.. (await customerPackages.ListForCustomerAsync(tenantId, customerId, cancellationToken).ConfigureAwait(false))
            .Where(p => p.ServiceId == serviceId && p.IsUsable(now))];
    }

    /// <summary>Pays for an attendee's places with sessions from one of their packages.</summary>
    public async Task RedeemAsync(
        int tenantId, long? actorUserId, long appointmentAttendeeId, long customerPackageId, BookingSource source = BookingSource.Staff,
        CancellationToken cancellationToken = default)
    {
        var configuration = await EnabledAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (source == BookingSource.Public && !configuration.PackageRedemptionOnline)
        {
            throw new DomainValidationException("Packages.NotOnline");
        }

        await customerPackages.RedeemAsync(tenantId, actorUserId, appointmentAttendeeId, customerPackageId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BookingConfiguration> EnabledAsync(int tenantId, CancellationToken cancellationToken)
    {
        var configuration = await configurations.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return configuration.SessionPackages ? configuration : throw new DomainValidationException("Packages.Disabled");
    }
}

/// <summary>
/// Gives package sessions back, in the same transaction, when a booking command frees places (a cancelled
/// appointment returns every attendee's sessions; an attendee taken off returns theirs). Runs whatever the current
/// configuration, because sessions already used must be returned even if the business has since turned packages off.
/// </summary>
public sealed class PackageReturnGuard(ICustomerPackageRepository customerPackages) : IBookingCommandGuard
{
    public Task BeforePersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task AfterPersistAsync(BookingCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FreesCapacity && context.AppointmentId is { } appointmentId)
        {
            await customerPackages.ReturnAsync(context.TenantId, appointmentId, context.AppointmentAttendeeId, cancellationToken).ConfigureAwait(false);
        }
    }
}
