using Booker.Domain.Configuration;

namespace Booker.Application.Booking;

/// <summary>
/// Calculates prices and deposits on the server (ARCHITECTURE §7.2; never from the browser). The rate of a service
/// line is the price of the resource it holds when the service sets one for that resource, else the staff
/// member's own price, else the service's price. PerHour lines charge the rate per pricing unit (60 minutes unless
/// the business's time-based pricing says otherwise), rounded up to whole units when configured.
/// </summary>
public static class BookingPricingService
{
    public static (IReadOnlyList<PlannedService> Services, decimal? Total, decimal Deposit) Price(
        BookingConfiguration configuration, IReadOnlyList<PlanLine> lines, IReadOnlyList<PlannedService> services,
        IReadOnlyList<PlannedAllocation> staff, IReadOnlyList<PlannedAllocation> resources)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(staff);
        ArgumentNullException.ThrowIfNull(resources);

        var priced = new List<PlannedService>(services.Count);
        decimal? total = null;
        foreach (var service in services)
        {
            var details = lines[service.SequenceNo - 1].Details;
            var rate = Rate(details, service.SequenceNo, staff, resources);
            decimal? price = service.PricingMode switch
            {
                PricingMode.Free => null,
                PricingMode.PerHour => rate is null ? null : Math.Round(rate.Value * Units(configuration, service.DurationMinutes), 2, MidpointRounding.AwayFromZero),
                _ => rate,
            };

            priced.Add(service with { PriceAmount = price });
            if (price is not null)
            {
                total = (total ?? 0) + price.Value;
            }
        }

        return (priced, total, Deposit(configuration, total));
    }

    public static decimal Units(BookingConfiguration configuration, int durationMinutes)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var unit = Math.Max(1, configuration.PricingUnitMinutes);
        return configuration.PricingRoundsUp
            ? Math.Ceiling(durationMinutes / (decimal)unit)
            : durationMinutes / (decimal)unit;
    }

    public static decimal Deposit(BookingConfiguration configuration, decimal? total)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (total is not { } price || price <= 0)
        {
            return 0;
        }

        var deposit = configuration.DepositMode switch
        {
            "Fixed" => configuration.DepositValue ?? 0,
            "Percent" => Math.Round(price * (configuration.DepositValue ?? 0) / 100m, 2, MidpointRounding.AwayFromZero),
            "Full" => price,
            _ => 0,
        };
        return Math.Clamp(deposit, 0, price);
    }

    private static decimal? Rate(
        Management.ServiceDetails details, int sequenceNo, IReadOnlyList<PlannedAllocation> staff, IReadOnlyList<PlannedAllocation> resources)
    {
        var resourcePrice = resources
            .Where(a => a.SequenceNo == sequenceNo)
            .Select(a => details.ResourceOptions.FirstOrDefault(o => o.ResourceId == a.OwnerId)?.PriceOverride)
            .FirstOrDefault(p => p is not null);
        if (resourcePrice is not null)
        {
            return resourcePrice;
        }

        var staffPrice = staff
            .Where(a => a.SequenceNo == sequenceNo)
            .Select(a => details.StaffOptions.FirstOrDefault(o => o.StaffId == a.OwnerId)?.PriceOverride)
            .FirstOrDefault(p => p is not null);
        return staffPrice ?? details.Service.PriceAmount;
    }
}
