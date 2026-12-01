using LastClue.Application.Gameplay;
using LastClue.Application.GameState;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LastClue.Workers.Generation;

/// <summary>
/// Polls for due generation jobs and hands each cycle to the application processor. The
/// worker owns no game rule; it only supplies the loop, the scope and the shutdown token.
/// It waits for the startup recovery attempt before its first cycle.
/// </summary>
internal sealed class GenerationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<GenerationWorkerOptions> options,
    IConfiguration configuration,
    IRecoveryGate recoveryGate,
    ILogger<GenerationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
            return;

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Default")))
        {
            logger.LogWarning(
                "The generation worker is idle because no SQL Server connection is configured. " +
                "The readiness probe reports the same problem.");
            return;
        }

        if (settings.PollIntervalMilliseconds is < 50 or > 60_000)
        {
            throw new InvalidOperationException(
                "Generation:Worker:PollIntervalMilliseconds must be between 50 and 60000.");
        }

        try
        {
            await recoveryGate.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        var pollInterval = TimeSpan.FromMilliseconds(settings.PollIntervalMilliseconds);
        var retryDelay = pollInterval;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int processed;
                await using (var scope = scopeFactory.CreateAsyncScope())
                {
                    processed = await scope.ServiceProvider
                        .GetRequiredService<IGenerationJobProcessor>()
                        .ProcessDueJobsAsync(stoppingToken);
                }

                retryDelay = pollInterval;
                if (processed == 0)
                    await Task.Delay(pollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                retryDelay = TimeSpan.FromMilliseconds(
                    Math.Min(retryDelay.TotalMilliseconds * 2, 30_000));
                logger.LogError(exception,
                    "The generation cycle failed; retrying in {Delay} ms.",
                    retryDelay.TotalMilliseconds);
                try
                {
                    await Task.Delay(retryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
