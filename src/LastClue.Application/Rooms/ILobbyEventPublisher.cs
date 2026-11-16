namespace LastClue.Application.Rooms;

/// <summary>
/// Publishes LobbyUpdated events for lobby presence flips (a member's connected status
/// changing while the room is still in the lobby). Room mutations (join, leave, ready,
/// host transfer) publish their events inside RoomService's own transaction; this
/// publisher covers the only lobby changes that do not pass through RoomService.
/// </summary>
public interface ILobbyEventPublisher
{
    /// <summary>
    /// Bumps Rooms.StateVersion and writes exactly one LobbyUpdated outbox row for the
    /// room, carrying a fresh snapshot. No-op when the room is not in the Lobby status
    /// or the member is no longer active in the room (nothing observable changed).
    /// </summary>
    Task PublishPresenceChangedAsync(Guid roomId, string userId, CancellationToken cancellationToken = default);
}
