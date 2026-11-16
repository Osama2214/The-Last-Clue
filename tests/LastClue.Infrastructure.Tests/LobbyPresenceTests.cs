using LastClue.Application.Rooms;

namespace LastClue.Infrastructure.Tests;

public sealed class LobbyPresenceTests
{
    private static readonly Guid Room = Guid.NewGuid();
    private static readonly Guid OtherRoom = Guid.NewGuid();

    [Fact]
    public void Coming_online_and_going_offline_each_raise_exactly_one_event()
    {
        var presence = new LobbyPresence();
        var raised = new List<(Guid RoomId, string UserId)>();
        presence.PresenceChanged += (roomId, userId) => raised.Add((roomId, userId));

        presence.Connect(Room, "member-1", "tab-a");
        presence.Disconnect(Room, "member-1", "tab-a");

        Assert.Equal([(Room, "member-1"), (Room, "member-1")], raised);
    }

    [Fact]
    public void Extra_tabs_and_partial_disconnects_do_not_raise_events()
    {
        var presence = new LobbyPresence();
        var raised = new List<(Guid RoomId, string UserId)>();
        presence.PresenceChanged += (roomId, userId) => raised.Add((roomId, userId));

        presence.Connect(Room, "member-1", "tab-a");     // flip: offline -> online (event)
        presence.Connect(Room, "member-1", "tab-b");     // still online: no event
        presence.Disconnect(Room, "member-1", "tab-a");  // still online: no event
        presence.Disconnect(Room, "member-1", "tab-b");  // flip: online -> offline (event)
        presence.Disconnect(Room, "member-1", "tab-b");  // unknown now: no event

        Assert.Equal(2, raised.Count);
    }

    [Fact]
    public void Events_carry_the_room_and_the_member_and_rooms_are_independent()
    {
        var presence = new LobbyPresence();
        var raised = new List<(Guid RoomId, string UserId)>();
        presence.PresenceChanged += (roomId, userId) => raised.Add((roomId, userId));

        presence.Connect(Room, "member-1", "tab-a");
        presence.Connect(OtherRoom, "member-1", "tab-a");
        presence.Disconnect(Room, "member-1", "tab-a");

        Assert.Equal([(Room, "member-1"), (OtherRoom, "member-1"), (Room, "member-1")], raised);
        Assert.True(presence.IsConnected(OtherRoom, "member-1"));
        Assert.False(presence.IsConnected(Room, "member-1"));
    }

    [Fact]
    public void IsConnected_reflects_any_open_tab_and_unknown_members_are_offline()
    {
        var presence = new LobbyPresence();

        Assert.False(presence.IsConnected(Room, "member-1"));
        presence.Connect(Room, "member-1", "tab-a");
        Assert.True(presence.IsConnected(Room, "member-1"));
        presence.Connect(Room, "member-1", "tab-b");
        presence.Disconnect(Room, "member-1", "tab-a");
        Assert.True(presence.IsConnected(Room, "member-1"));
        presence.Disconnect(Room, "member-1", "tab-b");
        Assert.False(presence.IsConnected(Room, "member-1"));
    }
}
