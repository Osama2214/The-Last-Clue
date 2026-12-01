using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>Why a player left the game. The value is stored in the public event only.</summary>
public enum DepartureReason
{
    /// <summary>The player called the leave endpoint.</summary>
    Deliberate,

    /// <summary>The reconnect window expired before the player returned.</summary>
    GraceExpired,

    /// <summary>The player lost their connection again after using the reconnect window.</summary>
    RepeatLoss
}

/// <summary>Safe wire values for <see cref="DepartureReason"/>.</summary>
public static class DepartureReasons
{
    public static string ToWire(this DepartureReason reason) => reason switch
    {
        DepartureReason.Deliberate => ConnectionStatusReasons.DeliberateLeave,
        DepartureReason.GraceExpired => ConnectionStatusReasons.GraceExpired,
        DepartureReason.RepeatLoss => ConnectionStatusReasons.RepeatLoss,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown departure reason.")
    };
}

/// <summary>The result of applying a departure.</summary>
public sealed record DepartureResult(bool Departed, Guid GameId, bool Cancelled, string? Reason);

/// <summary>
/// Applies one departure. An innocent continues as an inactive player; a criminal or detective
/// cancels the game without points or a solution reveal; a spectator departure has no effect.
/// The second overload runs inside the caller's game transaction and never saves or commits.
/// </summary>
public interface IDepartureService
{
    /// <summary>Runs the departure as its own serialized game command.</summary>
    Task<DepartureResult> DepartAsync(
        Guid gameId,
        string userId,
        DepartureReason reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies the departure to an already locked game inside the caller's transaction. The
    /// caller owns <paramref name="nextVersion"/>, the save and the commit.
    /// </summary>
    Task<DepartureResult> DepartAsync(
        Game game,
        string userId,
        DepartureReason reason,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);
}
