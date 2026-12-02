using LastClue.Application.Domain;
using LastClue.Application.Settings;

namespace LastClue.Application.Gameplay;

/// <summary>The kind of result produced by one state-machine step.</summary>
public enum GameTransitionKind
{
    /// <summary>The game is not due, is paused, or is not in an active phase.</summary>
    Unchanged,

    /// <summary>The game moved to the next phase or the next round's Briefing.</summary>
    Advanced,

    /// <summary>Round three Accusation expired without a catch; the game needs finalization.</summary>
    RoundsExhausted,

    /// <summary>The game is already Completed or Cancelled and cannot change.</summary>
    Terminal
}

/// <summary>
/// One legal state-machine step. <see cref="PhaseEndsAt"/> is the new deadline only when
/// <see cref="Kind"/> is <see cref="GameTransitionKind.Advanced"/>.
/// </summary>
public sealed record GameTransition(
    GameTransitionKind Kind,
    byte Round,
    Phase Phase,
    DateTime? PhaseEndsAt,
    Phase FromPhase)
{
    public bool Changed => Kind == GameTransitionKind.Advanced;

    public bool RoundsExhausted => Kind == GameTransitionKind.RoundsExhausted;

    public bool IsTerminal => Kind is GameTransitionKind.RoundsExhausted or GameTransitionKind.Terminal;

    /// <summary>True when this step entered the clue-release phase of the same round.</summary>
    public bool EnteredClueRelease => Changed && Phase == global::LastClue.Application.Domain.Phase.ClueRelease;

    /// <summary>True when this step left an Accusation phase.</summary>
    public bool LeftAccusation => Changed && FromPhase == global::LastClue.Application.Domain.Phase.Accusation;
}

/// <summary>
/// Pure round and phase progression for rounds 1-3. The machine reads the frozen settings
/// snapshot once and never mutates the game; the caller applies the returned transition in
/// its own transaction. Paused is a logical Active substate, so a paused game never advances.
/// </summary>
public sealed class GameStateMachine
{
    private static readonly Phase[] PhaseOrder =
    [
        Phase.Briefing,
        Phase.Statements,
        Phase.Questioning,
        Phase.ClueRelease,
        Phase.Accusation
    ];

    private readonly GameSettings settings;

    public GameStateMachine(GameSettings settings)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>Creates a machine from the settings frozen into the game at startup.</summary>
    public static GameStateMachine For(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return new GameStateMachine(SettingsValidator.Parse(game.SettingsJson));
    }

    /// <summary>
    /// Returns the legal next state for <paramref name="now"/>. The game is not modified.
    /// A paused, terminal, starting, or not-yet-due game returns <see cref="GameTransitionKind.Unchanged"/>
    /// or <see cref="GameTransitionKind.Terminal"/>.
    /// </summary>
    public GameTransition Next(Game game, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (game.Status is GameStatus.Completed or GameStatus.Cancelled)
        {
            return new GameTransition(GameTransitionKind.Terminal, game.Round, game.Phase, game.PhaseEndsAt, game.Phase);
        }

        if (game.Status != GameStatus.Active || game.PauseStartedAt is not null)
        {
            return Unchanged(game);
        }

        if (game.PhaseEndsAt is not { } deadline || now < deadline)
        {
            return Unchanged(game);
        }

        var index = Array.IndexOf(PhaseOrder, game.Phase);
        if (index < 0)
        {
            throw new InvalidOperationException($"The game phase '{game.Phase}' is not part of the round cycle.");
        }

        if (index == PhaseOrder.Length - 1)
        {
            if (game.Round >= GameRules.MaximumRounds)
            {
                return new GameTransition(
                    GameTransitionKind.RoundsExhausted, game.Round, game.Phase, null, game.Phase);
            }

            var nextRound = checked((byte)(game.Round + 1));
            return new GameTransition(
                GameTransitionKind.Advanced,
                nextRound,
                Phase.Briefing,
                now.AddSeconds(settings.PhaseSeconds.Briefing),
                game.Phase);
        }

        var nextPhase = PhaseOrder[index + 1];
        return new GameTransition(
            GameTransitionKind.Advanced,
            game.Round,
            nextPhase,
            now.AddSeconds(SecondsFor(nextPhase)),
            game.Phase);
    }

    /// <summary>Returns the frozen duration of one phase in seconds.</summary>
    public int SecondsFor(Phase phase) => phase switch
    {
        Phase.Briefing => settings.PhaseSeconds.Briefing,
        Phase.Statements => settings.PhaseSeconds.Statements,
        Phase.Questioning => settings.PhaseSeconds.Questioning,
        Phase.ClueRelease => settings.PhaseSeconds.ClueRelease,
        Phase.Accusation => settings.PhaseSeconds.Accusation,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, "Unknown game phase.")
    };

    /// <summary>
    /// Marks the game paused at <paramref name="now"/>. The remaining phase time is frozen
    /// until <see cref="Resume"/> adds the actual pause interval.
    /// </summary>
    public static void ApplyPause(Game game, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Status != GameStatus.Active)
        {
            throw new InvalidOperationException("Only an active game can be paused.");
        }

        if (game.PauseStartedAt is not null)
        {
            return;
        }

        if (game.PhaseEndsAt is null)
        {
            throw new InvalidOperationException("An active game must have a phase deadline before it can be paused.");
        }

        game.PauseStartedAt = now;
    }

    /// <summary>
    /// Resumes a paused game and moves the deadline by the wall-clock interval the pause
    /// actually consumed. Calling it on a game that is not paused is a no-op.
    /// </summary>
    public static void Resume(Game game, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.PauseStartedAt is not { } startedAt)
        {
            return;
        }

        if (game.PhaseEndsAt is not { } deadline)
        {
            throw new InvalidOperationException("A paused game must have a phase deadline.");
        }

        var pausedFor = now - startedAt;
        if (pausedFor < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(now), "Resume cannot happen before the pause started.");
        }

        game.PhaseEndsAt = deadline + pausedFor;
        game.PauseStartedAt = null;
    }

    private static GameTransition Unchanged(Game game) =>
        new(GameTransitionKind.Unchanged, game.Round, game.Phase, game.PhaseEndsAt, game.Phase);
}
