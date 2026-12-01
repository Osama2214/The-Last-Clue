using LastClue.Application.Gameplay;
using LastClue.Web.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LastClue.Web.Recovery;

/// <summary>
/// Runs <see cref="IRecoveryService"/> once at host start. Polling workers await
/// <see cref="IRecoveryGate"/> before their first cycle, so recovery still finishes before they
/// begin even though this service runs in the background. A failed attempt is logged and the gate
/// is completed, so a database outage at startup cannot crash the host or deadlock the workers.
/// Database-less hosts (unit-test factories and seed runs) stay idle.
/// </summary>
internal sealed class RecoveryHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<DatabaseOptions> database,
    IOptions<RecoveryOptions> options,
    IRecoveryGate gate,
    ILogger<RecoveryHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (!options.Value.Enabled)
                return;

            var errors = ConfigurationRules.CoreErrors(database.Value);
            if (errors.Length != 0)
            {
                logger.LogWarning(
                    "Startup recovery is idle because the core configuration is invalid: {Errors}. " +
                    "The readiness probe reports the same problems.", string.Join(", ", errors));
                return;
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            var report = await scope.ServiceProvider.GetRequiredService<IRecoveryService>()
                .RecoverAsync(stoppingToken);

            logger.LogInformation(
                "Startup recovery completed. Starting games: {StartingGames}; active games: {ActiveGames}; " +
                "cancelled: {Cancelled}; jobs requeued: {JobsRequeued}; presence changes: {PresenceChanges}; " +
                "unsent outbox messages: {UnsentOutbox}; transitions applied: {Transitions}.",
                report.StartingGames,
                report.ActiveGames,
                report.GamesCancelled,
                report.JobsRequeued,
                report.PresenceChanges,
                report.UnsentOutboxMessages,
                report.TransitionsApplied);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception,
                "Startup recovery failed; polling workers will start without it and retry on their own schedule.");
        }
        finally
        {
            gate.Complete();
        }
    }
}
