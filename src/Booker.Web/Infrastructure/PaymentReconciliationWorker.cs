using Booker.Application.Payments;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Runs the Stripe reconciliation check (KB_SP_PaymentReconciliation_Check) every six hours and logs each problem by
/// rule and ids only, so monitoring can alert on it; administrators see the same list on /admin/reconciliation.
/// Off with Booker:Jobs:Enabled = false.
/// </summary>
public sealed partial class PaymentReconciliationWorker(
    IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock, ILogger<PaymentReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Booker:Jobs:Enabled", true))
        {
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Booker:Jobs:ReconciliationIntervalMinutes", 360), 5, 1440));
        using var timer = new PeriodicTimer(interval, clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                foreach (var issue in await scope.ServiceProvider.GetRequiredService<PaymentReconciliationService>().CheckAsync(null, stoppingToken).ConfigureAwait(false))
                {
                    LogIssue(logger, issue.RuleCode, issue.TenantId, issue.EntityType, issue.EntityId);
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

    [LoggerMessage(Level = LogLevel.Critical, Message = "Payment reconciliation: {RuleCode} for tenant {TenantId}, {EntityType} {EntityId}.")]
    private static partial void LogIssue(ILogger logger, string ruleCode, int? tenantId, string entityType, string entityId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Payment reconciliation failed; it runs again at the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
