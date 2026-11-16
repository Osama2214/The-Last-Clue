using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Persistence;
using LastClue.Web.Configuration;
using LastClue.Web.Realtime;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LastClue.Web.IntegrationTests;

public sealed class LobbyEventApiTests(LobbyEventTestDatabase database)
    : IClassFixture<LobbyEventTestDatabase>
{
    [SqlServerFact]
    public async Task Each_lobby_mutation_writes_exactly_one_event()
    {
        using var host = database.CreateClient();
        await SignInAsync(host, "Mutation Host");
        var room = await CreateRoomAsync(host);
        Assert.Single(await FetchRowsAsync(room.RoomId));

        using var player = database.CreateClient();
        await SignInAsync(player, "Mutation Player");
        await JoinAsync(player, room.Code);
        Assert.Equal(2, (await FetchRowsAsync(room.RoomId)).Count);

        var path = $"/api/v1/rooms/{room.RoomId:D}";
        using var ready = await AccountRequests.WriteAsync(
            player, HttpMethod.Put, path + "/ready", new { isReady = true });
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(3, (await FetchRowsAsync(room.RoomId)).Count);

        using var left = await AccountRequests.WriteAsync(host, HttpMethod.Post, path + "/leave");
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);
        var rows = await FetchRowsAsync(room.RoomId);
        Assert.Equal(4, rows.Count);
        // Each event carries its own strictly increasing room version.
        Assert.Equal(new long[] { 1, 2, 3, 4 },
            rows.Select(row => (long)row.StateVersion).ToArray());
        Assert.Equal(4L, await RoomVersionAsync(room.RoomId));
        Assert.All(rows, row => Assert.Equal("LobbyUpdated", row.EventType));
    }

    [SqlServerFact]
    public async Task Each_event_carries_the_full_lobby_snapshot()
    {
        using var host = database.CreateClient();
        var hostId = await SignInAsync(host, "Snapshot Host");
        var room = await CreateRoomAsync(host);

        using var player = database.CreateClient();
        var playerId = await SignInAsync(player, "Snapshot Player");
        await JoinAsync(player, room.Code);
        var path = $"/api/v1/rooms/{room.RoomId:D}";
        using var ready = await AccountRequests.WriteAsync(
            player, HttpMethod.Put, path + "/ready", new { isReady = true });
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        var payloads = (await FetchRowsAsync(room.RoomId))
            .Select(row => JsonSerializer.Deserialize<LobbyUpdatedDto>(row.PayloadJson)!)
            .ToArray();

        // Room creation: the host is the only member, not ready, not connected yet.
        var created = payloads[0];
        Assert.Equal(room.RoomId, created.RoomId);
        Assert.Equal(hostId, created.HostUserId);
        var hostMember = Assert.Single(created.Members);
        Assert.Equal(hostId, hostMember.UserId);
        Assert.False(hostMember.IsReady);
        Assert.False(hostMember.IsConnected);
        Assert.False(string.IsNullOrWhiteSpace(hostMember.Name));
        Assert.False(string.IsNullOrWhiteSpace(hostMember.AvatarSeed));

        // Join: two members, joining cleared everyone's readiness, still offline.
        var joined = payloads[1];
        Assert.Equal(2, joined.Members.Count);
        Assert.All(joined.Members, member => Assert.False(member.IsReady));
        Assert.All(joined.Members, member => Assert.False(member.IsConnected));

        // Ready toggle: exactly that member is ready.
        var readyEvent = payloads[2];
        Assert.True(readyEvent.Members.Single(member => member.UserId == playerId).IsReady);
        Assert.False(readyEvent.Members.Single(member => member.UserId == hostId).IsReady);
        Assert.Equal(new long[] { 1, 2, 3 }, payloads.Select(payload => payload.Version).ToArray());
    }

    [SqlServerFact]
    public async Task Presence_flips_publish_one_event_each_and_only_for_current_members()
    {
        using var host = database.CreateClient();
        var hostId = await SignInAsync(host, "Presence Host");
        var room = await CreateRoomAsync(host);

        using var player = database.CreateClient();
        var playerId = await SignInAsync(player, "Presence Player");
        await JoinAsync(player, room.Code);
        Assert.Equal(2, (await FetchRowsAsync(room.RoomId)).Count);

        var presence = database.Factory.Services.GetRequiredService<LobbyPresence>();
        presence.Connect(room.RoomId, playerId, "player-tab");
        await PublishPresenceAsync(room.RoomId, playerId);
        var connected = ParsePayload((await FetchRowsAsync(room.RoomId)).Single(row => row.StateVersion == 3));
        Assert.True(connected.Members.Single(member => member.UserId == playerId).IsConnected);
        Assert.False(connected.Members.Single(member => member.UserId == hostId).IsConnected);
        Assert.Equal(3L, connected.Version);

        presence.Connect(room.RoomId, hostId, "host-tab");
        await PublishPresenceAsync(room.RoomId, hostId);
        Assert.Equal(4, (await FetchRowsAsync(room.RoomId)).Count);

        // A flip for a member who already left the room changes nothing observable.
        using var left = await AccountRequests.WriteAsync(
            player, HttpMethod.Post, $"/api/v1/rooms/{room.RoomId:D}/leave");
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);
        Assert.Equal(5, (await FetchRowsAsync(room.RoomId)).Count);
        var afterLeave = ParsePayload((await FetchRowsAsync(room.RoomId)).Last());
        Assert.Equal(hostId, afterLeave.HostUserId);
        Assert.Single(afterLeave.Members, member => member.UserId == hostId);

        presence.Disconnect(room.RoomId, playerId, "player-tab");
        await PublishPresenceAsync(room.RoomId, playerId);
        await PublishPresenceAsync(room.RoomId, "never-joined");
        Assert.Equal(5, (await FetchRowsAsync(room.RoomId)).Count);
        Assert.Equal(5L, await RoomVersionAsync(room.RoomId));
    }

    [SqlServerFact]
    public async Task A_host_transfer_is_announced_with_the_new_host()
    {
        using var host = database.CreateClient();
        await SignInAsync(host, "Transfer Host");
        var room = await CreateRoomAsync(host);

        using var player = database.CreateClient();
        var playerId = await SignInAsync(player, "Transfer Player");
        await JoinAsync(player, room.Code);

        // The player is online, so the host leaving hands the room to them.
        database.Factory.Services.GetRequiredService<LobbyPresence>()
            .Connect(room.RoomId, playerId, "transfer-tab");
        using var left = await AccountRequests.WriteAsync(
            host, HttpMethod.Post, $"/api/v1/rooms/{room.RoomId:D}/leave");
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);

        var rows = await FetchRowsAsync(room.RoomId);
        Assert.Equal(3, rows.Count);
        var transferred = ParsePayload(rows.Last());
        Assert.Equal(playerId, transferred.HostUserId);
        Assert.Equal(playerId, Assert.Single(transferred.Members).UserId);
        Assert.True(Assert.Single(transferred.Members).IsConnected);
    }

    [SqlServerFact]
    public async Task The_presence_watcher_publishes_events_from_real_connection_flips()
    {
        using var host = database.CreateClient();
        await SignInAsync(host, "Watcher Host");
        var room = await CreateRoomAsync(host);

        using var player = database.CreateClient();
        var playerId = await SignInAsync(player, "Watcher Player");
        await JoinAsync(player, room.Code);
        Assert.Equal(2, (await FetchRowsAsync(room.RoomId)).Count);

        // The hosted watcher is disabled by the fixture; run the real one manually so
        // exactly this chain is under test: presence event -> channel -> publisher -> outbox.
        var watcher = new LobbyPresenceWatcher(
            database.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            database.Factory.Services.GetRequiredService<LobbyPresence>(),
            NullLogger<LobbyPresenceWatcher>.Instance,
            Options.Create(new LobbyPresenceWatcherOptions { Enabled = true }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await watcher.StartAsync(cancellation.Token);
        try
        {
            database.Factory.Services.GetRequiredService<LobbyPresence>()
                .Connect(room.RoomId, playerId, "watcher-tab");

            var rows = await WaitForRowsAsync(room.RoomId, 3);
            var connected = ParsePayload(rows.Last());
            Assert.Equal(3L, connected.Version);
            Assert.True(connected.Members.Single(member => member.UserId == playerId).IsConnected);
            Assert.True(rows.TrueForAll(row => row.EventType == "LobbyUpdated"));
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }

    private async Task PublishPresenceAsync(Guid roomId, string userId)
    {
        await using var scope = database.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ILobbyEventPublisher>()
            .PublishPresenceChangedAsync(roomId, userId);
    }

    private static LobbyUpdatedDto ParsePayload(OutboxMessage row) =>
        JsonSerializer.Deserialize<LobbyUpdatedDto>(row.PayloadJson)!;

    private async Task<string> SignInAsync(HttpClient client, string displayName)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var body = new { email, displayName, password = LobbyEventTestDatabase.Password };
        using var registered = await AccountRequests.PostAsync(client, "register", body);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await AccountRequests.PostAsync(client, "login", body);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        await using var scope = database.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        return (await users.FindByEmailAsync(email))!.Id;
    }

    private static async Task<CreatedRoom> CreateRoomAsync(HttpClient client)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, "/api/v1/rooms", new { language = "en" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedRoom>())!;
    }

    private static async Task JoinAsync(HttpClient client, string code)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, "/api/v1/rooms/join", new { code });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<List<OutboxMessage>> FetchRowsAsync(Guid roomId)
    {
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.OutboxMessages.AsNoTracking()

            .Where(message => message.RoomId == roomId)
            .OrderBy(message => message.StateVersion)
            .ToListAsync();
    }

    private async Task<long> RoomVersionAsync(Guid roomId)
    {
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Rooms.AsNoTracking()
            .Where(room => room.Id == roomId)
            .Select(room => (long)room.StateVersion)
            .SingleAsync();
    }

    private async Task<List<OutboxMessage>> WaitForRowsAsync(Guid roomId, int expected)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var rows = await FetchRowsAsync(roomId);
            if (rows.Count == expected)
                return rows;
            await Task.Delay(50);
        }
        return await FetchRowsAsync(roomId);
    }

    private sealed record CreatedRoom(Guid RoomId, string Code);
}
