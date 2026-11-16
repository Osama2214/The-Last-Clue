using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;

namespace LastClue.Web.IntegrationTests;

// ============================================================================
// P1-T4-09 step 2 — hub membership checks with the .NET SignalR client,
// connected to the AccountTestDatabase host through the in-memory TestServer
// (direct WebSocket, cookies replayed from a HubTestSession):
//
//   * non-member JoinRoom rejected (plus the unauthenticated variant)
//   * cannot join another user's group — the hub exposes no way to request a
//     group directly; JoinRoom is the only room-group path and validates
//     membership per room, so a player in room B cannot enter room A's group
//   * events reach members only — the same group send that reaches a member
//     cannot reach a connected non-member, and cross-room events never arrive
//   * bonus: a connected member is reported as connected in the snapshots
//     (presence flip -> LobbyUpdated with the full snapshot)
// ============================================================================

public sealed class HubTests(AccountTestDatabase database) : IClassFixture<AccountTestDatabase>
{
    private static readonly TimeSpan ExpectTimeout = TimeSpan.FromSeconds(20);

    private TestServer Server => database.Factory.Server;

    [SqlServerFact]
    public async Task JoinRoom_rejects_unauthenticated_and_non_member_connections()
    {
        using var host = await HubTestSession.CreateAsync(Server, "Hub Host");
        var room = await host.CreateRoomAsync();

        // Unauthenticated: whether the hub endpoint rejects the connection at
        // start or the security-stamp check inside JoinRoom rejects the invoke
        // depends on the hub's authorization setup - both must reject.
        var anonymous = HubTestSession.BuildConnection(Server, cookies: null);
        var started = true;
        try
        {
            await anonymous.StartAsync();
        }
        catch (Exception)
        {
            started = false;
        }
        if (started)
        {
            await Assert.ThrowsAnyAsync<HubException>(
                () => anonymous.InvokeAsync("JoinRoom", room.RoomId));
            await anonymous.DisposeAsync();
        }

        // Authenticated, but not a member of this room.
        using var outsider = await HubTestSession.CreateAsync(Server, "Hub Outsider");
        await using var outsiderConnection = outsider.ConnectHub();
        await outsiderConnection.StartAsync();
        await Assert.ThrowsAnyAsync<HubException>(
            () => outsiderConnection.InvokeAsync("JoinRoom", room.RoomId));
    }

    [SqlServerFact]
    public async Task Lobby_events_reach_members_only()
    {
        using var host = await HubTestSession.CreateAsync(Server, "Hub Host");
        using var member = await HubTestSession.CreateAsync(Server, "Hub Member");
        using var outsider = await HubTestSession.CreateAsync(Server, "Hub Outsider");
        var room = await host.CreateRoomAsync();
        await member.JoinAsync(room.Code!);

        await using var memberConnection = member.ConnectHub();
        using var memberEvents = new LobbyEventCollector(memberConnection);
        await memberConnection.StartAsync();
        await memberConnection.InvokeAsync("JoinRoom", room.RoomId);

        await using var outsiderConnection = outsider.ConnectHub();
        using var outsiderEvents = new LobbyEventCollector(outsiderConnection);
        await outsiderConnection.StartAsync();
        await Assert.ThrowsAnyAsync<HubException>(
            () => outsiderConnection.InvokeAsync("JoinRoom", room.RoomId));

        // One lobby mutation: a third player joins the room over HTTP.
        using var third = await HubTestSession.CreateAsync(Server, "Hub Third");
        await third.JoinAsync(room.Code!);

        var mutation = await memberEvents.WaitForAsync(
            envelope => envelope.Payload?.Members?.Count == 3, ExpectTimeout);
        Assert.Equal(room.RoomId, mutation.RoomId);
        Assert.Equal(mutation.StateVersion, mutation.Payload!.Version);

        var received = memberEvents.Snapshot();
        for (var index = 1; index < received.Count; index++)
        {
            Assert.True(received[index].StateVersion > received[index - 1].StateVersion,
                "Lobby events arrived out of version order: "
                + string.Join(", ", received.Select(envelope => envelope.StateVersion)));
        }
        Assert.Equal(received.Count,
            received.Select(envelope => envelope.EventId).Distinct().Count());
        Assert.All(received, envelope => Assert.Equal(room.RoomId, envelope.RoomId));

        // The outsider is connected to the same hub but never joined the room
        // group, so the send that reached the member cannot reach them.
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(0, outsiderEvents.Count);
    }

    [SqlServerFact]
    public async Task Membership_in_one_room_grants_no_access_to_another_rooms_events()
    {
        using var hostA = await HubTestSession.CreateAsync(Server, "Hub Host A");
        using var hostB = await HubTestSession.CreateAsync(Server, "Hub Host B");
        var roomA = await hostA.CreateRoomAsync();
        var roomB = await hostB.CreateRoomAsync();

        await using var connectionB = hostB.ConnectHub();
        using var eventsB = new LobbyEventCollector(connectionB);
        await connectionB.StartAsync();
        await connectionB.InvokeAsync("JoinRoom", roomB.RoomId);          // own room: allowed

        // The same connection cannot join another room's group.
        await Assert.ThrowsAnyAsync<HubException>(
            () => connectionB.InvokeAsync("JoinRoom", roomA.RoomId));

        using var joinerA = await HubTestSession.CreateAsync(Server, "Hub Joiner A");
        using var joinerB = await HubTestSession.CreateAsync(Server, "Hub Joiner B");
        await joinerA.JoinAsync(roomA.Code!);
        await joinerB.JoinAsync(roomB.Code!);

        await eventsB.WaitForAsync(
            envelope => envelope.RoomId == roomB.RoomId
                && envelope.Payload?.Members?.Count == 2,
            ExpectTimeout);                                               // own room: delivered

        await Task.Delay(TimeSpan.FromSeconds(2));
        var snapshot = eventsB.Snapshot();
        Assert.All(snapshot, envelope => Assert.NotEqual(roomA.RoomId, envelope.RoomId));
        Assert.Contains(snapshot, envelope => envelope.RoomId == roomB.RoomId);
    }

    [SqlServerFact]
    public async Task A_connected_member_is_reported_connected_in_the_lobby_snapshots()
    {
        using var host = await HubTestSession.CreateAsync(Server, "Presence Host");
        using var member = await HubTestSession.CreateAsync(Server, "Presence Member");
        var room = await host.CreateRoomAsync();
        var memberId = (await member.JoinAsync(room.Code!))
            .Members!.Single(m => m.UserId != room.Host).UserId;

        await using var connection = member.ConnectHub();
        using var events = new LobbyEventCollector(connection);
        await connection.StartAsync();
        await connection.InvokeAsync("JoinRoom", room.RoomId);

        // The presence flip publishes a full snapshot in which the member is
        // connected and the still-offline host is not.
        var flip = await events.WaitForAsync(
            envelope => envelope.Payload?.Members?.Any(
                m => m.UserId == memberId && m.IsConnected) == true,
            ExpectTimeout);
        Assert.False(flip.Payload!.Members!.Single(m => m.UserId == room.Host).IsConnected);
    }
}
