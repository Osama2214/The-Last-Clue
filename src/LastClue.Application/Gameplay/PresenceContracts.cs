using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Records individual game connections and turns the last-connection-lost rule into grace,
/// pause, reconnect and departure transitions. All methods serialize on the game row and write
/// the matching outbox events in the same transaction as the state change.
/// </summary>
public interface IGamePresenceService
{
    /// <summary>
    /// Registers one hub connection. Opening an extra tab writes no event; returning inside the
    /// grace window clears the grace and resumes the shared clock when no other grace remains.
    /// </summary>
    Task RegisterAsync(
        Guid gameId,
        string userId,
        string connectionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes one hub connection. Losing the last live connection starts the single grace
    /// window and pauses the game; losing it again, or after the window was used, departs the
    /// player. Closing one of several tabs changes nothing.
    /// </summary>
    Task CloseAsync(
        Guid gameId,
        string userId,
        string connectionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Startup recovery for one locked Active game: closes stale connections, starts grace for
    /// disconnected players who still have it, and departs players who already used it. The
    /// caller owns <paramref name="nextVersion"/>, the save and the commit. Returns the number
    /// of players whose presence state changed.
    /// </summary>
    Task<int> RecoverAsync(
        Game game,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);
}
