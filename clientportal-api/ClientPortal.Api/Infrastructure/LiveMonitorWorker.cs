using ClientPortal.Core.Services.Live;

namespace ClientPortal.Api.Infrastructure;

/// <summary>
/// Every two minutes: alerts the shifts that are still short of people some time after they started (see
/// <see cref="ILiveDashboardService.RunCoverageAlertsAsync"/>). Each shift is judged once, so running it on several servers sends at most a
/// duplicate in the moment they overlap. A failed run is logged and tried again on the next tick.
/// </summary>
public sealed class LiveMonitorWorker(IServiceScopeFactory scopes, ILogger<LiveMonitorWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var alerted = await scope.ServiceProvider.GetRequiredService<ILiveDashboardService>().RunCoverageAlertsAsync(stoppingToken);
                if (alerted > 0)
                    logger.LogInformation("Posts not covered: {Count} shift(s) alerted", alerted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The coverage alert run failed; it will be tried again shortly");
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
