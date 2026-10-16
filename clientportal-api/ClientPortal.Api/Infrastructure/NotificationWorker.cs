using ClientPortal.Core.Services;

namespace ClientPortal.Api.Infrastructure;

/// <summary>
/// Every minute, announces notices whose scheduled time has come; once a day, clears out old notifications. Both are safe to repeat and to run
/// on several servers (see <see cref="INotificationMaintenance"/>). A failed run is logged and tried again on the next tick.
/// </summary>
public sealed class NotificationWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<NotificationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PurgeEvery = TimeSpan.FromHours(24);
    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var maintenance = scope.ServiceProvider.GetRequiredService<INotificationMaintenance>();

                var announced = await maintenance.AnnounceDueNoticesAsync(stoppingToken);
                if (announced > 0)
                    logger.LogInformation("Notices announced as they went live: {Count}", announced);

                if (clock.GetUtcNow() - _lastPurge >= PurgeEvery)
                {
                    var purged = await maintenance.PurgeOldAsync(stoppingToken);
                    _lastPurge = clock.GetUtcNow();
                    logger.LogInformation("Old notifications deleted: {Count}", purged);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The notification housekeeping run failed; it will be tried again shortly");
            }

            try
            {
                await Task.Delay(Tick, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
