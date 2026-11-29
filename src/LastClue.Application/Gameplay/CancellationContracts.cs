using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>Safe, public cancellation reasons. Never put provider names or case content in a reason.</summary>
public static class CancellationReasons
{
    public const string EssentialPlayerDeparted = "An essential player left the game.";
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
    Task<CancellationResult> CancelAsync(
        Guid gameId,
        string reason,
        CancellationToken cancellationToken = default);
}
