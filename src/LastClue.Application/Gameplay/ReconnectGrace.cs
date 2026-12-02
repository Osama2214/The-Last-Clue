using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Pure reconnect-grace rules shared by the hub, the grace-expiry timer and startup recovery.
/// The rules never inspect a role: every role gets the same visible pause and the same single
/// window. The caller owns the transaction, the state version and the outbox events.
/// </summary>
public static class ReconnectGrace
{
    /// <summary>
    /// Starts the player's only grace window after their last live connection closes.
    /// Returns false when the player already used the window, which means the loss is a
    /// departure instead. The shared pause starts at most once, even when several players
    /// lose their connection at the same time.
    /// </summary>
    public static bool TryBegin(Game game, GamePlayer player, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(player);

        if (player.GraceUsed)
            return false;

        player.GraceUsed = true;
        Open(game, player, now, fromRecovery: false);
        return true;
    }

    /// <summary>
    /// Opens a window after a server restart. The restart is not the player's loss, so it
    /// neither needs nor spends their own grace.
    /// </summary>
    public static void BeginRecovery(Game game, GamePlayer player, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(player);
        Open(game, player, now, fromRecovery: true);
    }

    /// <summary>
    /// Closes the window because the player came back. A quick return (a page refresh or a
    /// brief drop) gives the grace back, at most <see cref="GameRules.MaxQuickReconnects"/>
    /// times per game so nobody can keep the clock frozen by reconnecting in a loop.
    /// Returns true when the game resumed and the caller must publish a phase event.
    /// </summary>
    public static bool Reconnect(Game game, GamePlayer player, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(player);

        if (!player.GraceFromRecovery
            && player.GraceUsed
            && player.GraceUntil is { } until
            && now <= until.AddSeconds(GameRules.QuickReconnectSeconds - GameRules.ReconnectGraceSeconds)
            && player.QuickReconnects < GameRules.MaxQuickReconnects)
        {
            player.GraceUsed = false;
            player.QuickReconnects++;
        }

        return End(game, player, now);
    }

    private static void Open(Game game, GamePlayer player, DateTime now, bool fromRecovery)
    {
        player.GraceUntil = now.AddSeconds(GameRules.ReconnectGraceSeconds);
        player.GraceFromRecovery = fromRecovery;
        // A game without a running deadline has no clock to pause.
        if (game.PauseStartedAt is null && game.PhaseEndsAt is not null)
            GameStateMachine.ApplyPause(game, now);
    }

    /// <summary>
    /// Clears one player's grace and resumes the shared clock when no other grace remains.
    /// Returns true when the game resumed and the caller must publish a phase event.
    /// </summary>
    public static bool End(Game game, GamePlayer player, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(player);

        player.GraceUntil = null;
        player.GraceFromRecovery = false;
        if (HasOutstandingGrace(game) || game.PauseStartedAt is null)
            return false;

        GameStateMachine.Resume(game, now);
        return true;
    }

    /// <summary>True while at least one player still has an open reconnect window.</summary>
    public static bool HasOutstandingGrace(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return game.Players.Any(player => player.GraceUntil is not null);
    }
}
