using Booker.Application.Notifications;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Runs SMS and email notifications (spec §27–§30) every 30 seconds: booking events into messages, reminder
/// planning, low-balance alerts, automatic top-ups, sending and settlement. The queue lives in SQL Server and every
/// step is a stored procedure, so several instances can run side by side. Off with Booker:Jobs:Enabled = false.
/// </summary>
public sealed partial class NotificationWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock, ILogger<NotificationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Booker:Jobs:Enabled", true))
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Booker:Jobs:NotificationIntervalSeconds", 30), 5, 3600));
        using var timer = new PeriodicTimer(interval, clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SmsAutomationService>().RunOnceAsync(null, stoppingToken).ConfigureAwait(false);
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

    [LoggerMessage(Level = LogLevel.Error, Message = "The notification pass failed; it runs again at the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
