using LastClue.Application.Domain;

namespace LastClue.Application.Interfaces;

/// <summary>
/// Writes outbox events through the caller's own DbContext so the event commits
/// atomically with the state change that produced it. Nothing is dispatched until
/// the surrounding transaction commits.
/// </summary>
/// <remarks>
/// The room/game target is expressed through separate methods instead of one nullable
/// pair, so "exactly one target" is guaranteed by the compiler rather than by a runtime
/// check (the OutboxMessages table also enforces it with a CHECK constraint).
/// </remarks>
public interface IOutboxWriter
{
    /// <summary>
    /// Adds a room-scoped Public event (delivered to the "room:{roomId}" group).
    /// Room events are Public-only because the hub has no per-user room groups.
    /// </summary>
    OutboxMessage AddRoom(Guid roomId, long stateVersion, string eventType, string payloadJson);

    /// <summary>
    /// Adds a game-scoped Public event (delivered to the "game:{gameId}" group).
    /// Public events never carry secrets.
    /// </summary>
    OutboxMessage AddGame(Guid gameId, long stateVersion, string eventType, string payloadJson);

    /// <summary>
    /// Adds a game-scoped Private event for exactly one member (delivered to the
    /// "user:{gameId}:{userId}" group). The audience is re-checked at dispatch time:
    /// members who left, were deactivated or were arrested after the write do not
    /// receive the event.
    /// </summary>
    OutboxMessage AddPrivate(Guid gameId, string userId, long stateVersion, string eventType, string payloadJson);
}
