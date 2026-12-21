using Booker.Application.Payments;

namespace Booker.Web.Infrastructure;

/// <summary>One plan price's Stripe ids, from configuration (Stripe:Prices).</summary>
public sealed class StripePriceSetting
{
    public string Plan { get; set; } = string.Empty;

    public string Currency { get; set; } = "GBP";

    public string Interval { get; set; } = "Month";

    public string PriceId { get; set; } = string.Empty;

    public string? ProductId { get; set; }
}

/// <summary>
/// At start-up, links each plan's list price to the Stripe price configured for this environment (test or live), so
/// that Checkout sells the right price and webhooks map a subscription's price back to its plan (ARCHITECTURE §10.3).
/// A missing or wrong entry is logged; the plan is then simply not sold online.
/// </summary>
public sealed partial class StripePriceSync(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<StripePriceSync> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var prices = configuration.GetSection(StripeCommerceOptions.Section + ":Prices").Get<List<StripePriceSetting>>() ?? [];
        if (prices.Count == 0)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPaymentRepository>();
        foreach (var price in prices.Where(p => !string.IsNullOrWhiteSpace(p.PriceId)))
        {
            try
            {
                await repository.SetPlanPriceStripeIdsAsync(price.Plan, price.Currency, price.Interval, price.PriceId, price.ProductId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Booker.Domain.Exceptions.BookerException exception)
            {
                LogFailed(logger, price.Plan, price.Currency, price.Interval, exception.ReasonCode);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Stripe price for {Plan} {Currency} {Interval} could not be linked ({Reason}).")]
    private static partial void LogFailed(ILogger logger, string plan, string currency, string interval, string reason);
}
