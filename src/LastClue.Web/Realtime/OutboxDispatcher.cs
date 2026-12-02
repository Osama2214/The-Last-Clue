using LastClue.Application.Gameplay;
using LastClue.Web.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LastClue.Web.Realtime;

/// <summary>
/// Polls the outbox and hands each batch to <see cref="OutboxBatchProcessor"/>. The
/// polling loop lives here and only here, which keeps the batch processor directly
/// constructible for integration tests with a fake hub context.
///
/// The dispatcher stays idle when the core configuration is invalid (the readiness
/// probe reports the same errors) and backs off exponentially when a cycle fails, so
/// a temporarily unavailable database cannot flood the logs.
/// </summary>
internal sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxDispatcher> logger,
    IOptions<OutboxDispatcherOptions> options,
    IRecoveryGate recoveryGate) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
            return;
        if (settings.PollIntervalMilliseconds is < 50 or > 3_600_000)
            throw new InvalidOperationException(
                "Outbox:Dispatcher:PollIntervalMilliseconds must be between 50 and 3600000.");
        if (settings.BatchSize is < 1 or > 1_000)
            throw new InvalidOperationException(
                "Outbox:Dispatcher:BatchSize must be between 1 and 1000.");

        // Database-less hosts (unit test factories, seed runs) stay quiet: invalid core
        // configuration is reported by the readiness probe, not by a crashing loop.
        await using (var bootScope = scopeFactory.CreateAsyncScope())
        {
            var databaseOptions = bootScope.ServiceProvider
                .GetRequiredService<IOptions<DatabaseOptions>>().Value;
            var errors = ConfigurationRules.CoreErrors(databaseOptions);
            if (errors.Length != 0)
            {
                logger.LogWarning(
                    "The outbox dispatcher is idle because the core configuration is invalid: {Errors}. " +
                    "The readiness probe reports the same problems.", string.Join(", ", errors));
                return;
            }
        }

        var pollInterval = TimeSpan.FromMilliseconds(settings.PollIntervalMilliseconds);
        var retryDelay = pollInterval;
        try
        {
            await recoveryGate.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int processed;
                await using (var scope = scopeFactory.CreateAsyncScope())
                {
                    processed = await scope.ServiceProvider.GetRequiredService<OutboxBatchProcessor>()
                        .DispatchPendingBatchAsync(stoppingToken);
                }

                retryDelay = pollInterval;
                if (processed == 0)
                    await Task.Delay(pollInterval, stoppingToken);
                // A full batch means backlog: continue immediately in the next iteration.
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
                    "The outbox dispatch cycle failed; retrying in {Delay} ms.",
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
