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
///
/// The same scan expires reconnect grace deadlines: a player whose <c>GraceUntil</c> passed is
/// departed exactly once under the same version guard, and the shared clock resumes when no other
/// grace remains.
/// </summary>
internal sealed class PhaseTimerProcessor(
    AppDbContext database,
    GameCommandRunner runner,
    IClueReleaseService clueRelease,
    IEnumerable<IAccusationOutcomeService> outcomes,
    IFinalizationService finalization,
    IDepartureService departure,
    ITrialStepper trials,
    IncidentService incidents,
    IClock clock) : IPhaseTimerProcessor
{
    private const int BatchSize = 100;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<int> ProcessDueAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var graceExpiries = await ExpireGracesAsync(now, cancellationToken);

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

        return processed + graceExpiries;
    }

    private async Task<int> ExpireGracesAsync(DateTime now, CancellationToken cancellationToken)
    {
        var candidates = await (
            from player in database.GamePlayers.AsNoTracking()
            join game in database.Games.AsNoTracking() on player.GameId equals game.Id
            where player.GraceUntil != null
                && player.GraceUntil <= now
                && game.Status == GameStatus.Active
            orderby player.GraceUntil, player.GameId, player.UserId
            select new { player.GameId, player.UserId, game.StateVersion })
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var processed = 0;
        foreach (var candidate in candidates)
        {
            try
            {
                await runner.ExecuteSystemAsync(
                    candidate.GameId,
                    candidate.StateVersion,
                    "grace-expiry",
                    (game, nowUtc, nextVersion, token) =>
                        ExpireGraceAsync(game, candidate.UserId, nowUtc, nextVersion, token),
                    cancellationToken);
                processed++;
            }
            catch (ConflictException)
            {
                // The grace was cleared, extended, or the game changed after the scan.
            }
            catch (NotFoundException)
            {
                // The player or game disappeared between the scan and the lock.
            }
        }

        return processed;
    }

    private async Task<GameCommandChange> ExpireGraceAsync(
        Game game, string userId, DateTime now, long nextVersion, CancellationToken cancellationToken)
    {
        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();

        if (game.Status != GameStatus.Active)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

        if (player.GraceUntil is not { } deadline || deadline > now)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

        var result = await departure.DepartAsync(
            game, userId, DepartureReason.GraceExpired, now, nextVersion, cancellationToken);

        var events = new List<OutboxMessage>();
        var response = new GameCommandResponse(200, JsonSerializer.SerializeToElement(new
        {
            departed = result.Departed,
            cancelled = result.Cancelled,
            stateVersion = nextVersion
        }, JsonOptions));

        if (!result.Departed)
        {
            // A spectator cannot depart. Clear the stale grace so the scan does not retry it
            // forever, and resume when this was the last outstanding window.
            player.GraceUntil = null;
            if (game.PauseStartedAt is not null && !ReconnectGrace.HasOutstandingGrace(game))
            {
                GameStateMachine.Resume(game, now);
                events.Add(PhaseChanged(game, nextVersion));
            }
        }

        return new GameCommandChange(response, events);
    }

    private static OutboxMessage PhaseChanged(Game game, long nextVersion) => new()
    {
        Audience = OutboxAudience.Public,
        EventType = GameEvents.PhaseChanged,
        PayloadJson = JsonSerializer.Serialize(new
        {
            gameId = game.Id,
            round = game.Round,
            phase = game.Phase.ToString(),
            deadline = game.PhaseEndsAt,
            isPaused = game.PauseStartedAt is not null,
            stateVersion = nextVersion
        }, JsonOptions)
    };

    private async Task<GameCommandChange> AdvanceAsync(
        Game game, DateTime now, long nextVersion, CancellationToken cancellationToken)
    {
        var machine = GameStateMachine.For(game);
        var transition = machine.Next(game, now);

        // A trial in progress owns the Accusation clock: its stages end before the phase does.
        if (game.Phase == Phase.Accusation && (transition.RoundsExhausted || transition.LeftAccusation))
        {
            var step = await trials.StepAsync(game, now, nextVersion, cancellationToken);
            if (step is not null)
            {
                return new GameCommandChange(
                    step.Response ?? new GameCommandResponse(200, JsonSerializer.SerializeToElement(new
                    {
                        advanced = false,
                        trial = true,
                        stateVersion = nextVersion
                    }, JsonOptions)),
                    step.Events);
            }
        }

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

        // The round's random event, if this phase is the one it waits for.
        events.AddRange(await incidents.FireDueAsync(game, now, nextVersion, cancellationToken));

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
