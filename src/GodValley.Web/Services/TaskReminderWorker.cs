using GodValley.Application.Features.Tasks;

namespace GodValley.Web.Services;

/// <summary>Checks once a minute for tasks that need a reminder. The site runs as one instance, so nothing is sent twice.</summary>
public sealed class TaskReminderWorker(IServiceScopeFactory scopes, ILogger<TaskReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<TaskReminderService>().SendDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Task reminders could not be sent; trying again in a minute");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { } // shutting down
    }
}
