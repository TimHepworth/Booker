using Booker.Application.Sms;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Housekeeping for SMS credit wallets (SMS.md §3): every minute, returns the credits of reservations that expired
/// without being consumed or released; every few hours, reconciles every wallet with its ledger and logs any that do
/// not agree (tenant ids only). Off with Booker:Jobs:Enabled = false (tests drive it themselves).
/// </summary>
public sealed partial class SmsWalletWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock, ILogger<SmsWalletWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan ReconcileEvery = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Booker:Jobs:Enabled", true))
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Booker:Jobs:SmsIntervalSeconds", 60), 5, 3600));
        var nextReconcile = clock.GetUtcNow();
        using var timer = new PeriodicTimer(interval, clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var wallet = scope.ServiceProvider.GetRequiredService<SmsWalletService>();
                while (await wallet.ReleaseExpiredAsync(100, stoppingToken).ConfigureAwait(false) == 100)
                {
                    // Keep going while whole batches come back.
                }

                if (clock.GetUtcNow() >= nextReconcile)
                {
                    nextReconcile = clock.GetUtcNow() + ReconcileEvery;
                    foreach (var mismatch in await wallet.ReconcileAsync(null, stoppingToken).ConfigureAwait(false))
                    {
                        LogMismatch(logger, mismatch.TenantId, mismatch.AvailableCredits, mismatch.LedgerAvailable, mismatch.ReservedCredits, mismatch.LedgerReserved);
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }
        }
        while (await WaitAsync(timer, stoppingToken).ConfigureAwait(false));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "SMS wallet of tenant {TenantId} does not agree with its ledger: available {Available} vs {LedgerAvailable}, reserved {Reserved} vs {LedgerReserved}.")]
    private static partial void LogMismatch(ILogger logger, int tenantId, int available, int ledgerAvailable, int reserved, int ledgerReserved);

    [LoggerMessage(Level = LogLevel.Error, Message = "SMS wallet housekeeping failed; it runs again at the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
