using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Tasks;

namespace GodValley.Web.Services;

/// <summary>
/// Once a minute, sends due task reminders and releases website bookings that were not confirmed in time. The site runs as one
/// instance, so nothing is done twice.
/// </summary>
public sealed class EveryMinuteWorker(IServiceScopeFactory scopes, ILogger<EveryMinuteWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                await RunAsync<TaskReminderService>("Task reminders", s => s.SendDueAsync(stoppingToken));
                await RunAsync<BookingService>("Releasing unconfirmed bookings", s => s.ReleaseExpiredAsync(stoppingToken));
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { } // shutting down
    }

    private async Task RunAsync<TService>(string what, Func<TService, Task> work) where TService : notnull
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await work(scope.ServiceProvider.GetRequiredService<TService>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "{Job} failed; trying again in a minute", what);
        }
    }
}
