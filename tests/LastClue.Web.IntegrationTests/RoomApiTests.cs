using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

// ============================================================================
// P1-T4-09 step 1 — QA suite for the room/lobby HTTP API:
//   create, join, full-room rejection, starting/active rejection, unknown code,
//   double membership, host transfer, empty-room closing, readiness clearing.
//
// Adjacent deep-dives intentionally stay in their own files: code-collision
// retry and join rate limiting (RoomTests), one-event-per-mutation and payload
// snapshots (LobbyEventApiTests). This file is the consolidated acceptance pass
// the task asks for; each fact re-verifies one behavior end to end through the
// public API surface only.
// ============================================================================

public sealed class RoomApiTests(AccountTestDatabase database) : IClassFixture<AccountTestDatabase>
{
    [SqlServerFact]
    public async Task Create_returns_the_room_the_host_and_version_one()
    {
        using var host = database.CreateClient();
        await SignInPlayerAsync(host);

        var room = await CreateAsync(host, "ar");     // Arabic creation works like English

        Assert.NotEqual(Guid.Empty, room.RoomId);
        Assert.Matches("^[A-Za-z0-9]{6}$", room.Code!);
        Assert.Equal(1L, room.StateVersion);
        Assert.NotNull(room.Members);
        var member = Assert.Single(room.Members);
        Assert.Equal(room.Host, member.UserId);       // creator = host = only member
        Assert.False(member.IsReady);
    }

    [SqlServerFact]
    public async Task A_second_membership_is_rejected_for_both_create_and_join()
    {
        using var host = database.CreateClient();
        using var otherHost = database.CreateClient();
        using var member = database.CreateClient();
        await SignInPlayerAsync(host);
        await SignInPlayerAsync(otherHost);
        await SignInPlayerAsync(member);

        var room = await CreateAsync(host);
        var other = await CreateAsync(otherHost);
        await JoinAsync(member, room.Code!);

        using var secondRoom = await WriteAsync(member, "", new { language = "en" });
        await AssertErrorAsync(secondRoom, HttpStatusCode.Conflict, "ALREADY_IN_ROOM");

        using var crossJoin = await WriteAsync(member, "/join", new { code = other.Code });
        await AssertErrorAsync(crossJoin, HttpStatusCode.Conflict, "ALREADY_IN_ROOM");
    }

    [SqlServerFact]
    public async Task Join_rejects_unknown_codes()
    {
        using var host = database.CreateClient();
        await SignInPlayerAsync(host);

        using var missing = await WriteAsync(host, "/join", new { code = "000000" });
        await AssertErrorAsync(missing, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [SqlServerFact]
    public async Task Join_rejects_rooms_that_are_starting_or_active()
    {
        using var host = database.CreateClient();
        using var player = database.CreateClient();
        await SignInPlayerAsync(host);
        await SignInPlayerAsync(player);
        var room = await CreateAsync(host);

        await using var scope = database.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await context.Rooms.SingleAsync(candidate => candidate.Id == room.RoomId);

        foreach (var status in new[] { RoomStatus.Starting, RoomStatus.Active })
        {
            saved.Status = status;
            await context.SaveChangesAsync();
            using var closed = await WriteAsync(player, "/join", new { code = room.Code });
            await AssertErrorAsync(closed, HttpStatusCode.Conflict, "ROOM_NOT_OPEN");
        }

        saved.Status = RoomStatus.Lobby;
        await context.SaveChangesAsync();
        await JoinAsync(player, room.Code!);          // the rejection was status-based only
    }

    [SqlServerFact]
    public async Task The_ninth_member_is_rejected_and_the_room_stays_at_eight()
    {
        using var host = database.CreateClient();
        await SignInPlayerAsync(host);
        var room = await CreateAsync(host);

        for (var index = 0; index < 7; index++)
        {
            using var other = database.CreateClient();
            await SignInPlayerAsync(other);
            await JoinAsync(other, room.Code!);
        }

        using var ninth = database.CreateClient();
        await SignInPlayerAsync(ninth);
        using var full = await WriteAsync(ninth, "/join", new { code = room.Code });
        await AssertErrorAsync(full, HttpStatusCode.Conflict, "ROOM_FULL");

        await using var scope = database.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(8, await context.RoomMembers.CountAsync(member => member.RoomId == room.RoomId));
        Assert.Equal(8, await context.OutboxMessages.CountAsync(message => message.RoomId == room.RoomId));
    }

    [SqlServerFact]
    public async Task A_departing_host_transfers_to_the_longest_present_connected_member()
    {
        using var host = database.CreateClient();
        using var early = database.CreateClient();
        using var late = database.CreateClient();
        foreach (var client in new[] { host, early, late })
        {
            await SignInPlayerAsync(client);
        }

        var room = await CreateAsync(host);
        var earlyId = (await JoinAsync(early, room.Code!))
            .Members!.Single(member => member.UserId != room.Host).UserId;
        var lateId = (await JoinAsync(late, room.Code!))
            .Members!.Single(member => member.UserId != room.Host && member.UserId != earlyId).UserId;

        var presence = database.Factory.Services.GetRequiredService<LobbyPresence>();
        presence.Connect(room.RoomId, earlyId!, "roomapi-early");
        presence.Connect(room.RoomId, lateId!, "roomapi-late");

        await LeaveAsync(host, room.RoomId);

        var view = await ViewAsync(early, room.RoomId);
        Assert.Equal(earlyId, view.Host);             // longest-present connected member wins
        Assert.Equal(2, view.Members!.Count);
    }

    [SqlServerFact]
    public async Task The_last_member_leaving_closes_the_room()
    {
        using var host = database.CreateClient();
        using var player = database.CreateClient();
        await SignInPlayerAsync(host);
        await SignInPlayerAsync(player);

        var room = await CreateAsync(host);
        await JoinAsync(player, room.Code!);

        await LeaveAsync(host, room.RoomId);          // host leaves, the member remains
        await LeaveAsync(player, room.RoomId);        // the last member leaves

        await using var scope = database.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await context.Rooms.AsNoTracking()
            .SingleAsync(candidate => candidate.Id == room.RoomId);
        Assert.Equal(RoomStatus.Closed, saved.Status);
        Assert.Null(saved.HostUserId);

        // Membership ended with the room: the former member cannot read it anymore.
        using var gone = await player.GetAsync($"/api/v1/rooms/{room.RoomId:D}");
        await AssertErrorAsync(gone, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [SqlServerFact]
    public async Task Membership_changes_clear_readiness_for_everyone()
    {
        using var host = database.CreateClient();
        using var first = database.CreateClient();
        using var second = database.CreateClient();
        using var third = database.CreateClient();
        await SignInPlayerAsync(host);
        await SignInPlayerAsync(first);
        await SignInPlayerAsync(second);

        var room = await CreateAsync(host);
        var firstId = (await JoinAsync(first, room.Code!))
            .Members!.Single(member => member.UserId != room.Host).UserId;
        var secondId = (await JoinAsync(second, room.Code!))
            .Members!.Single(member => member.UserId != room.Host && member.UserId != firstId).UserId;

        await ReadyAsync(first, room.RoomId, true);
        await ReadyAsync(second, room.RoomId, true);
        Assert.All((await ViewAsync(host, room.RoomId)).Members!,
            member => Assert.Equal(member.UserId == firstId || member.UserId == secondId, member.IsReady));

        await SignInPlayerAsync(third);
        var thirdId = (await JoinAsync(third, room.Code!))
            .Members!.Single(member => member.UserId != room.Host
                && member.UserId != firstId && member.UserId != secondId).UserId;

        Assert.All((await ViewAsync(host, room.RoomId)).Members!,   // joining resets everyone
            member => Assert.False(member.IsReady));

        await ReadyAsync(first, room.RoomId, true);
        await ReadyAsync(second, room.RoomId, true);
        await ReadyAsync(third, room.RoomId, true);
        Assert.All((await ViewAsync(host, room.RoomId)).Members!,
            member => Assert.Equal(member.UserId != room.Host, member.IsReady));

        await LeaveAsync(second, room.RoomId);                      // leaving resets everyone
        var remaining = (await ViewAsync(host, room.RoomId)).Members!;
        Assert.Equal(3, remaining.Count);
        Assert.All(remaining, member => Assert.False(member.IsReady));
    }

    // ========================================================================
    // Helpers (RoomTests conventions)
    // ========================================================================

    private static async Task SignInPlayerAsync(HttpClient client)
    {
        var body = new
        {
            email = $"{Guid.NewGuid():N}@example.test",
            displayName = "Investigator",
            password = AccountTestDatabase.Password
        };
        using var register = await AccountRequests.PostAsync(client, "register", body);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        using var login = await AccountRequests.PostAsync(client, "login", body);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private static async Task<TestLobbyView> CreateAsync(HttpClient client, string language = "en")
    {
        using var response = await WriteAsync(client, "", new { language });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TestLobbyView>())!;
    }

    private static async Task<TestLobbyView> JoinAsync(HttpClient client, string code)
    {
        using var response = await WriteAsync(client, "/join", new { code });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TestLobbyView>())!;
    }

    private static async Task ReadyAsync(HttpClient client, Guid roomId, bool isReady)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Put, $"/api/v1/rooms/{roomId:D}/ready", new { isReady });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task LeaveAsync(HttpClient client, Guid roomId)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, $"/api/v1/rooms/{roomId:D}/leave");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<TestLobbyView> ViewAsync(HttpClient client, Guid roomId) =>
        (await client.GetFromJsonAsync<TestLobbyView>($"/api/v1/rooms/{roomId:D}"))!;

    private static Task<HttpResponseMessage> WriteAsync(HttpClient client, string suffix, object body) =>
        AccountRequests.WriteAsync(client, HttpMethod.Post, "/api/v1/rooms" + suffix, body);

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, error.GetProperty("code").GetString());
    }
}
