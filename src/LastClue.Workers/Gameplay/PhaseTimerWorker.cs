using LastClue.Application.Gameplay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LastClue.Workers.Gameplay;

/// <summary>
/// Polls the database once per second and hands each cycle to the application processor.
/// The worker owns no game rule; it supplies the loop, the scope and the shutdown token.
/// </summary>
internal sealed class PhaseTimerWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<PhaseTimerWorkerOptions> options,
    ILogger<PhaseTimerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
            return;

        if (settings.PollIntervalMilliseconds is < 100 or > 60_000)
        {
            throw new InvalidOperationException(
                "Gameplay:PhaseTimer:PollIntervalMilliseconds must be between 100 and 60000.");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(settings.PollIntervalMilliseconds));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await scope.ServiceProvider
                        .GetRequiredService<IPhaseTimerProcessor>()
                        .ProcessDueAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception,
                        "The phase-timer cycle failed; the next tick will retry.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }
}
