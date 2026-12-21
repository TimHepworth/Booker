using Booker.Application.Payments;

namespace Booker.Web.Infrastructure;

/// <summary>Wakes the Stripe worker when a webhook has been stored, so payments confirm within seconds.</summary>
public sealed class StripeWorkSignal : IDisposable
{
    private readonly SemaphoreSlim signal = new(0, 1);

    public void Notify()
    {
        if (signal.CurrentCount == 0)
        {
            try
            {
                signal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signalled.
            }
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => signal.Dispose();
}

/// <summary>
/// Processes the Stripe webhook inbox (ARCHITECTURE §10.2) as soon as an event arrives, and at least every
/// Booker:Jobs:StripeIntervalSeconds (default 60), retrying failed events with backoff. Each run also closes the
/// Stripe sessions of payments whose hold has ended. Off with Booker:Jobs:Enabled = false (tests drive it themselves).
/// </summary>
public sealed partial class StripeWorker(IServiceScopeFactory scopes, StripeWorkSignal signal, IConfiguration configuration, ILogger<StripeWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Booker:Jobs:Enabled", true))
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Booker:Jobs:StripeIntervalSeconds", 60), 5, 3600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<StripeWebhookProcessor>();
                while (await processor.ProcessPendingAsync(20, stoppingToken).ConfigureAwait(false) > 0)
                {
                    // Keep going while there is work.
                }

                await scope.ServiceProvider.GetRequiredService<CustomerPaymentService>().CloseStaleCheckoutsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }

            try
            {
                await signal.WaitAsync(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Stripe processing failed; it runs again at the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
