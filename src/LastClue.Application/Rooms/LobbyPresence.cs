namespace LastClue.Application.Rooms;

/// <summary>
/// In-memory singleton that tracks live SignalR connections per (room, member).
/// Multiple tabs of the same member share one presence entry; the member counts as
/// connected while at least one connection is open.
///
/// Raises <see cref="PresenceChanged"/> after a member's connected status flips
/// (offline to online or online to offline), which is the only observable change for
/// the lobby payload: opening a second tab or closing one of several tabs does not
/// raise an event. The event is invoked outside the internal lock.
///
/// ATTENTION (P1-T4-07): this file REPLACES the existing LobbyPresence.cs. It keeps
/// the previous public surface (Connect, Disconnect, IsConnected) and only adds the
/// PresenceChanged event plus the raise sites. Diff against your current file before
/// replacing, and port any additional members you may have.
/// </summary>
public sealed class LobbyPresence
{
    private readonly object _gate = new();
    private readonly Dictionary<(Guid RoomId, string UserId), HashSet<string>> _connections = [];

    /// <summary>Raised after a member's connected status flips. Arguments: roomId, userId.</summary>
    public event Action<Guid, string>? PresenceChanged;

    /// <summary>Registers a connection for the member and raises the flip event when they come online.</summary>
    public void Connect(Guid roomId, string userId, string connectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        bool becameConnected;
        lock (_gate)
        {
            var key = (roomId, userId);
            if (!_connections.TryGetValue(key, out var connections))
            {
                connections = [];
                _connections[key] = connections;
            }
            becameConnected = connections.Count == 0;
            connections.Add(connectionId);
        }

        if (becameConnected)
            PresenceChanged?.Invoke(roomId, userId);
    }

    /// <summary>Removes a connection and raises the flip event when the member goes offline.</summary>
    public void Disconnect(Guid roomId, string userId, string connectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        bool becameDisconnected;
        lock (_gate)
        {
            var key = (roomId, userId);
            if (_connections.TryGetValue(key, out var connections))
            {
                connections.Remove(connectionId);
                becameDisconnected = connections.Count == 0;
                if (becameDisconnected)
                    _connections.Remove(key);
            }
            else
            {
                becameDisconnected = false;
            }
        }

        if (becameDisconnected)
            PresenceChanged?.Invoke(roomId, userId);
    }
    public void RemoveMember(Guid roomId, string userId)
    {
        lock (_gate)
            _connections.Remove((roomId, userId));
    }
    /// <summary>True while the member has at least one open connection in the room.</summary>
    public bool IsConnected(Guid roomId, string userId)
    {
        lock (_gate)
            return _connections.ContainsKey((roomId, userId));
    }
}
