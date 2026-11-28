using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Outbox;
using LastClue.Infrastructure.Persistence;
using LastClue.Infrastructure.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LastClue.Infrastructure.Tests;

public sealed class LobbyEventSqlTests(SqlServerRepositoryFixture fixture)
    : IClassFixture<SqlServerRepositoryFixture>
{
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [SqlServerFact]
    public async Task The_snapshot_lists_members_in_join_order_with_readiness_and_presence()
    {
        var lobby = await SeedLobbyAsync();
        await using var scope = fixture.CreateScope();
        var presence = new LobbyPresence();
        presence.Connect(lobby.RoomId, lobby.EarlyUserId, "snapshot-tab");
        var builder = new LobbySnapshotBuilder(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(), presence);

        var snapshot = await builder.BuildAsync(lobby.RoomId, lobby.HostUserId, 7);

        Assert.Equal(lobby.RoomId, snapshot.RoomId);
        Assert.Equal(lobby.HostUserId, snapshot.HostUserId);
        Assert.Equal(7L, snapshot.Version);
        Assert.Equal(new[] { lobby.HostUserId, lobby.EarlyUserId, lobby.LateUserId },
            snapshot.Members.Select(member => member.UserId).ToArray());
        Assert.All(snapshot.Members, member => Assert.False(member.IsReady));
        Assert.Equal(
            new[] { false, true, false },
            snapshot.Members.Select(member => member.IsConnected).ToArray());
        Assert.All(snapshot.Members, member =>
        {
            Assert.False(string.IsNullOrWhiteSpace(member.Name));
            Assert.False(string.IsNullOrWhiteSpace(member.AvatarSeed));
        });
    }

    [Fact]
    public void The_payload_uses_the_documented_property_names()
    {
        // Serialization only - no database needed. An empty lobby keeps the members
        // array present and empty, never missing.
        var json = JsonSerializer.Serialize(new LobbyUpdatedDto(Guid.NewGuid(), "host-user", [], 2));
        using var document = JsonDocument.Parse(json);

        var root = document.RootElement;
        Assert.Equal(new[] { "hostUserId", "members", "roomId", "version" },
            root.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());
        Assert.Equal(2L, root.GetProperty("version").GetInt64());
        Assert.Empty(root.GetProperty("members").EnumerateArray());

        var withMember = JsonSerializer.Serialize(new LobbyUpdatedDto(
            Guid.NewGuid(), null,
            [new LobbyMemberDto("user-1", "Name", "seed", true, false)], 1));
        using var memberDocument = JsonDocument.Parse(withMember);
        var member = memberDocument.RootElement.GetProperty("members").EnumerateArray().Single();
        Assert.Equal(new[] { "avatarSeed", "isConnected", "isReady", "name", "userId" },
            member.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());
    }

    [SqlServerFact]
    public async Task Each_presence_flip_bumps_the_version_and_writes_exactly_one_event()
    {
        var lobby = await SeedLobbyAsync();
        await using var scope = fixture.CreateScope();
        var presence = new LobbyPresence();
        var (publisher, database) = CreatePublisher(scope, presence);

        presence.Connect(lobby.RoomId, lobby.EarlyUserId, "tab-a");
        await publisher.PublishPresenceChangedAsync(lobby.RoomId, lobby.EarlyUserId);

        var connected = Assert.Single(await RowsAsync(database, lobby.RoomId));
        Assert.Equal(LobbyEvents.LobbyUpdated, connected.EventType);
        Assert.Equal(OutboxAudience.Public, connected.Audience);
        Assert.Equal(2, connected.StateVersion);
        var payload = JsonSerializer.Deserialize<LobbyUpdatedDto>(connected.PayloadJson)!;
        Assert.Equal(2L, payload.Version);
        Assert.Equal(
            new[] { false, true, false },
            payload.Members.Select(member => member.IsConnected).ToArray());
        Assert.Equal(2L, await RoomVersionAsync(database, lobby.RoomId));

        presence.Disconnect(lobby.RoomId, lobby.EarlyUserId, "tab-a");
        await publisher.PublishPresenceChangedAsync(lobby.RoomId, lobby.EarlyUserId);

        var rows = await RowsAsync(database, lobby.RoomId);
        Assert.Equal(2, rows.Count);
        var disconnected = rows.Single(row => row.StateVersion == 3);
        var offlinePayload = JsonSerializer.Deserialize<LobbyUpdatedDto>(disconnected.PayloadJson)!;
        Assert.All(offlinePayload.Members, member => Assert.False(member.IsConnected));
        Assert.Equal(3L, await RoomVersionAsync(database, lobby.RoomId));
    }

    [SqlServerFact]
    public async Task Flips_for_non_members_non_lobby_rooms_or_missing_rooms_are_ignored()
    {
        var lobby = await SeedLobbyAsync();
        await using var scope = fixture.CreateScope();
        var (publisher, database) = CreatePublisher(scope, new LobbyPresence());

        // The member left the room before the flip was published.
        await publisher.PublishPresenceChangedAsync(lobby.RoomId, "never-joined");
        // A room whose game already started has no live lobby.
        await publisher.PublishPresenceChangedAsync(lobby.ActiveRoomId, lobby.HostUserId);
        // A room that does not exist.
        await publisher.PublishPresenceChangedAsync(Guid.NewGuid(), lobby.HostUserId);

        Assert.Empty(await RowsAsync(database, lobby.RoomId));
        Assert.Empty(await RowsAsync(database, lobby.ActiveRoomId));
        Assert.Equal(1L, await RoomVersionAsync(database, lobby.RoomId));
    }

    [SqlServerFact]
    public async Task Concurrent_publishes_commit_with_distinct_versions_and_two_events()
    {
        var lobby = await SeedLobbyAsync();
        var presence = new LobbyPresence();
        presence.Connect(lobby.RoomId, lobby.HostUserId, "host-tab");
        presence.Connect(lobby.RoomId, lobby.EarlyUserId, "early-tab");

        var firstScope = fixture.CreateScope();
        var secondScope = fixture.CreateScope();
        try
        {
            var (first, _) = CreatePublisher(firstScope, presence);
            var (second, _) = CreatePublisher(secondScope, presence);

            await Task.WhenAll(
                first.PublishPresenceChangedAsync(lobby.RoomId, lobby.HostUserId),
                second.PublishPresenceChangedAsync(lobby.RoomId, lobby.EarlyUserId));
        }
        finally
        {
            await firstScope.DisposeAsync();
            await secondScope.DisposeAsync();
        }

        await using var verify = fixture.CreateScope();
        var database = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await RowsAsync(database, lobby.RoomId);
        Assert.Equal(2, rows.Count);
        // Both events landed, each with its own strictly increasing version.
        Assert.Equal(new long[] { 2, 3 },
            rows.Select(row => (long)row.StateVersion).OrderBy(version => version).ToArray());
        Assert.Equal(3L, await RoomVersionAsync(database, lobby.RoomId));
        // The seeded lobby has three active members (host, early, late).
        Assert.All(rows, row =>
            Assert.Equal(3, JsonSerializer.Deserialize<LobbyUpdatedDto>(row.PayloadJson)!.Members.Count));
    }

    private static (LobbyEventPublisher Publisher, AppDbContext Database) CreatePublisher(
        AsyncServiceScope scope, LobbyPresence presence)
    {
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var builder = new LobbySnapshotBuilder(database, presence);
        var writer = new OutboxWriter(database, TimeProvider.System);
        var publisher = new LobbyEventPublisher(database, writer, builder,
            NullLogger<LobbyEventPublisher>.Instance);
        return (publisher, database);
    }

    private static async Task<List<OutboxMessage>> RowsAsync(AppDbContext database, Guid roomId) =>
        await database.OutboxMessages.AsNoTracking()
            .Where(message => message.RoomId == roomId)
            .OrderBy(message => message.StateVersion)
            .ToListAsync();

    private static async Task<long> RoomVersionAsync(AppDbContext database, Guid roomId) =>
        await database.Rooms.AsNoTracking()
            .Where(room => room.Id == roomId)
            .Select(room => room.StateVersion)
            .SingleAsync();

    private sealed record SeededLobby(
        Guid RoomId, Guid ActiveRoomId, string HostUserId, string EarlyUserId, string LateUserId);

    private async Task<SeededLobby> SeedLobbyAsync()
    {
        await using var scope = fixture.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var host = new AppUser { DisplayName = "Lobby host", AvatarSeed = Guid.NewGuid().ToString("N"), CreatedAt = Now };
        var early = new AppUser { DisplayName = "Lobby early", AvatarSeed = Guid.NewGuid().ToString("N"), CreatedAt = Now };
        var late = new AppUser { DisplayName = "Lobby late", AvatarSeed = Guid.NewGuid().ToString("N"), CreatedAt = Now };
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Lobby,
            HostUserId = host.Id,
            StateVersion = 1,
            CreatedAt = Now
        };
        var activeRoom = new Room
        {
            Id = Guid.NewGuid(),
            Code = Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Active,
            HostUserId = host.Id,
            StateVersion = 1,
            CreatedAt = Now
        };
        database.Users.AddRange(host, early, late);
        database.Rooms.AddRange(room, activeRoom);
        database.RoomMembers.AddRange(
            NewMember(room.Id, host.Id, Now.AddMinutes(-3)),
            NewMember(room.Id, early.Id, Now.AddMinutes(-2)),
            NewMember(room.Id, late.Id, Now.AddMinutes(-1)));
        await database.SaveChangesAsync();

        return new SeededLobby(room.Id, activeRoom.Id, host.Id, early.Id, late.Id);
    }

    private static RoomMember NewMember(Guid roomId, string userId, DateTime joinedAt) => new()
    {
        RoomId = roomId,
        UserId = userId,
        JoinedAt = joinedAt
    };
}
