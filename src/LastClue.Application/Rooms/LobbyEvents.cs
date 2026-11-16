namespace LastClue.Application.Rooms;

/// <summary>Event type names used by the lobby. Keep in sync with docs/events.md.</summary>
public static class LobbyEvents
{
    /// <summary>
    /// Full lobby snapshot (LobbyUpdatedDto payload) sent to the room:{roomId} group on
    /// room creation, join, leave, ready toggles, host changes and presence flips.
    /// </summary>
    public const string LobbyUpdated = "LobbyUpdated";
}
