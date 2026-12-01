using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>Safe, public cancellation reasons. Never put provider names or case content in a reason.</summary>
public static class CancellationReasons
{
    public const string EssentialPlayerDeparted = "An essential player left the game.";
    public const string EssentialPlayerGraceExpired = "An essential player did not reconnect in time.";
    public const string EssentialPlayerConnectionLost = "An essential player lost connection again.";
    public const string UnsafeRecovery = "The game could not be recovered safely.";
}

/// <summary>The outcome of a cancellation request.</summary>
public sealed record CancellationResult(bool Cancelled, Guid GameId, string? Reason);

/// <summary>
/// Cancels an unfinished game without points, achievements or a solution reveal. The routine is
/// shared by every cancel cause (essential departure, unsafe recovery) and is idempotent.
/// </summary>
public interface IGameCancellationService
{
    /// <summary>Runs the cancellation as its own serialized game command.</summary>
    Task<CancellationResult> CancelAsync(
        Guid gameId,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies the cancellation to an already locked game inside the caller's transaction. The
    /// caller owns <paramref name="nextVersion"/>, the save and the commit.
    /// </summary>
    Task<CancellationResult> CancelAsync(
        Game game,
        string reason,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);
}
