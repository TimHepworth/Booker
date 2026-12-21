using Booker.Application.Booking;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Runs the booking housekeeping every few minutes (Booker:Jobs:IntervalMinutes, default 5): expired payment holds,
/// expired waiting-list offers and the recurrence horizon. Turned off with Booker:Jobs:Enabled = false (the test
/// hosts do, and drive the job themselves). Each run has its own scope; a failure is logged and the next run tries again.
/// </summary>
public sealed partial class BookingMaintenanceWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<BookingMaintenanceWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Booker:Jobs:Enabled", true))
        {
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Booker:Jobs:IntervalMinutes", 5), 1, 60));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var outcome = await scope.ServiceProvider.GetRequiredService<BookingMaintenanceService>().RunAsync(stoppingToken).ConfigureAwait(false);
                LogRun(logger, outcome.HoldsReleased, outcome.OffersExpired, outcome.SeriesExtended, outcome.OccurrencesCreated, outcome.Conflicts);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Booking maintenance: {Holds} holds released, {Offers} offers expired, {Series} series extended ({Created} created, {Conflicts} conflicts).")]
    private static partial void LogRun(ILogger logger, int holds, int offers, int series, int created, int conflicts);

    [LoggerMessage(Level = LogLevel.Error, Message = "Booking maintenance failed; it runs again at the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
