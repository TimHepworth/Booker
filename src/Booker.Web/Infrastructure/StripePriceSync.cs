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

/// <summary>One SMS credit package price's Stripe ids, from configuration (Sms:Prices).</summary>
public sealed class SmsPriceSetting
{
    public string Package { get; set; } = string.Empty;

    public string Currency { get; set; } = "GBP";

    public string PriceId { get; set; } = string.Empty;

    public string? ProductId { get; set; }
}

/// <summary>
/// At start-up, links each plan's list price to the Stripe price configured for this environment (test or live), so
/// that Checkout sells the right price and webhooks map a subscription's price back to its plan (ARCHITECTURE §10.3).
/// SMS credit packages are linked the same way from Sms:Prices (spec §25: a one-time Stripe price per package).
/// A missing or wrong entry is logged; the plan is then simply not sold online.
/// </summary>
public sealed partial class StripePriceSync(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<StripePriceSync> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var prices = configuration.GetSection(StripeCommerceOptions.Section + ":Prices").Get<List<StripePriceSetting>>() ?? [];
        var smsPrices = configuration.GetSection(Booker.Application.Sms.SmsOptions.Section + ":Prices").Get<List<SmsPriceSetting>>() ?? [];
        if (prices.Count == 0 && smsPrices.Count == 0)
        {
            return;
        }

        try
        {
            await SyncAsync(prices, smsPrices, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not Booker.Domain.Exceptions.BookerException)
        {
            // The database may not be reachable yet (Phase 15): start anyway, so /health/ready reports it and the host can
            // retry, instead of the whole application failing to start. The ids are linked at the next start.
            LogUnavailable(logger, exception);
        }
    }

    private async Task SyncAsync(List<StripePriceSetting> prices, List<SmsPriceSetting> smsPrices, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sms = scope.ServiceProvider.GetRequiredService<Booker.Application.Sms.ISmsWalletRepository>();
        foreach (var price in smsPrices.Where(p => !string.IsNullOrWhiteSpace(p.PriceId)))
        {
            try
            {
                await sms.SetPackagePriceStripeIdsAsync(price.Package, price.Currency, price.PriceId, price.ProductId, cancellationToken).ConfigureAwait(false);
            }
            catch (Booker.Domain.Exceptions.BookerException exception)
            {
                LogSmsFailed(logger, price.Package, price.Currency, exception.ReasonCode);
            }
        }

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

    [LoggerMessage(Level = LogLevel.Error, Message = "Stripe prices could not be linked at start-up because the database was not available.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Stripe price for {Plan} {Currency} {Interval} could not be linked ({Reason}).")]
    private static partial void LogFailed(ILogger logger, string plan, string currency, string interval, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Stripe price for SMS package {Package} {Currency} could not be linked ({Reason}).")]
    private static partial void LogSmsFailed(ILogger logger, string package, string currency, string reason);
}
