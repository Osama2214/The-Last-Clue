using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Loads due Active games and advances each one under the game lock with the version the scan
/// observed. A stale timer, a paused game or a newer version is skipped. Leaving an Accusation
/// phase resolves the votes first; a terminal arrest finalizes the game instead of advancing, and a
/// round-three Accusation that expires without a catch finalizes the criminal win.
/// </summary>
internal sealed class PhaseTimerProcessor(
    AppDbContext database,
    GameCommandRunner runner,
    IClueReleaseService clueRelease,
    IEnumerable<IAccusationOutcomeService> outcomes,
    IFinalizationService finalization,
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
                && game.PhaseEndsAt <= now)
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

        if (transition.RoundsExhausted)
        {
            // Round three Accusation ended without a catch. The criminal wins; the game is
            // finalized here because the state machine has no next round to move to.
            var exhausted = await finalization.ApplyAsync(game, Outcome.CriminalWin, now, nextVersion, cancellationToken);
            return new GameCommandChange(exhausted.Response, exhausted.Events);
        }

        if (!transition.Changed)
        {
            // Not due any more, paused, or already terminal. The caller skips it.
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        }

        var events = new List<OutboxMessage>();

        // The outcome hook sees the round that just ended before the round counter moves.
        if (transition.LeftAccusation)
        {
            foreach (var outcome in outcomes)
            {
                var resolution = await outcome.ResolveAsync(game, now, nextVersion, cancellationToken);
                events.AddRange(resolution.Events);
                if (resolution.IsTerminal)
                {
                    return new GameCommandChange(
                        resolution.Response ?? new GameCommandResponse(
                            200,
                            JsonSerializer.SerializeToElement(new { advanced = false, stateVersion = nextVersion }, JsonOptions)),
                        events);
                }
            }
        }

        game.Round = transition.Round;
        game.Phase = transition.Phase;
        game.PhaseEndsAt = transition.PhaseEndsAt;

        events.Add(new OutboxMessage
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
        });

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
