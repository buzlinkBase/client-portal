using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Services.Operations;
using Microsoft.Extensions.Options;

namespace ClientPortal.Api.Infrastructure;

/// <summary>
/// Sends the guard-document expiry alerts once a day at the configured hour (Philippine time). Each alert is logged per document and step,
/// so running it again, or restarting the server, never sends one twice.
/// </summary>
public sealed class ReminderWorker(IServiceScopeFactory scopes, IOptions<PortalSettings> options, TimeProvider clock, ILogger<ReminderWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PhilippineOffset = TimeSpan.FromHours(8);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(UntilNextRun(), stoppingToken);
                await using var scope = scopes.CreateAsyncScope();
                var alerted = await scope.ServiceProvider.GetRequiredService<IVaultAlertService>().RunAlertsAsync(stoppingToken);
                logger.LogInformation("Guard document alerts: {Count} reported", alerted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The reminder run failed; it will be tried again tomorrow");
            }
        }
    }

    private TimeSpan UntilNextRun()
    {
        var localNow = clock.GetUtcNow().UtcDateTime + PhilippineOffset;
        var hour = Math.Clamp(options.Value.ReminderHour, 0, 23);
        var next = localNow.Date.AddHours(hour);
        if (next <= localNow)
            next = next.AddDays(1);
        return next - localNow;
    }
}

