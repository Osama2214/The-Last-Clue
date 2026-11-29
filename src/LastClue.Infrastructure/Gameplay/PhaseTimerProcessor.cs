using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Loads due Active games and advances each one under the game lock with the version the
/// scan observed. A stale timer, a paused game or a newer version is skipped. The round-3
/// Accusation terminal case is left for the Phase 2 outcome task, which owns finalization.
/// </summary>
internal sealed class PhaseTimerProcessor(
    AppDbContext database,
    GameCommandRunner runner,
    IClueReleaseService clueRelease,
    IEnumerable<IAccusationOutcomeService> outcomes,
    IClock clock) : IPhaseTimerProcessor
{
    private const int BatchSize = 100;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var due = await database.Games.AsNoTracking()
            .Where(game => game.Status == GameStatus.Active
                && game.PauseStartedAt == null
                && game.PhaseEndsAt != null
                && game.PhaseEndsAt <= now
                && !(game.Round == GameRules.MaximumRounds && game.Phase == Phase.Accusation))
            .OrderBy(game => game.PhaseEndsAt)
            .Take(BatchSize)
            .Select(game => new { game.Id, game.StateVersion })
            .ToListAsync(cancellationToken);

        var processed = 0;
        foreach (var candidate in due)
        {
            try
            {
                await runner.ExecuteSystemAsync(
                    candidate.Id,
                    candidate.StateVersion,
                    "phase-timer",
                    (game, nowUtc, nextVersion, token) => AdvanceAsync(game, nowUtc, nextVersion, token),
                    cancellationToken);
                processed++;
            }
            catch (ConflictException)
            {
                // A stale timer, a pause, a newer version or a game that is no longer due.
            }
            catch (NotFoundException)
            {
                // The game disappeared between the scan and the lock.
            }
        }

        return processed;
    }

    private async Task<GameCommandChange> AdvanceAsync(
        Game game, DateTime now, long nextVersion, CancellationToken cancellationToken)
    {
        var machine = GameStateMachine.For(game);
        var transition = machine.Next(game, now);
        if (!transition.Changed)
        {
            // Not due any more, paused, or the terminal round-3 signal. The caller skips it.
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        }

        // The outcome hook sees the round that just ended before the round counter moves.
        if (transition.LeftAccusation)
        {
            foreach (var outcome in outcomes)
            {
                await outcome.ResolveAsync(game, now, nextVersion, cancellationToken);
            }
        }

        game.Round = transition.Round;
        game.Phase = transition.Phase;
        game.PhaseEndsAt = transition.PhaseEndsAt;

        var events = new List<OutboxMessage>
        {
            new()
            {
                Audience = OutboxAudience.Public,
                EventType = GameEvents.PhaseChanged,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    gameId = game.Id,
                    round = game.Round,
                    phase = game.Phase.ToString(),
                    deadline = game.PhaseEndsAt,
                    isPaused = false,
                    stateVersion = nextVersion
                }, JsonOptions)
            }
        };

        if (transition.EnteredClueRelease)
        {
            await clueRelease.ReleaseCurrentRoundAsync(game, nextVersion, now, cancellationToken);
        }

        return new GameCommandChange(
            new GameCommandResponse(200, JsonSerializer.SerializeToElement(new
            {
                advanced = true,
                round = game.Round,
                phase = game.Phase.ToString(),
                stateVersion = nextVersion
            }, JsonOptions)),
            events);
    }
}
