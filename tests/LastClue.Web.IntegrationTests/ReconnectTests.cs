using System.Net;
using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.GameState;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// P2-T3-01/03/05 — the game hub records one PlayerConnections row per tab, loses presence only
/// when the last tab closes, refuses a non-member, and the leave endpoint applies the role rule.
/// The suite skips unless LAST_CLUE_TEST_SQLSERVER is set.
/// </summary>
public sealed class ReconnectTests(StartupTestDatabase database)
    : IClassFixture<StartupTestDatabase>, IAsyncLifetime
{
    private const string Password = StartupTestDatabase.Password;
    private static readonly TimeSpan ExpectTimeout = TimeSpan.FromSeconds(20);

    private readonly List<HttpClient> _clients = [];
    private readonly List<HubTestSession> _sessions = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _clients)
            client.Dispose();
        foreach (var session in _sessions)
            session.Dispose();
        await Task.CompletedTask;
    }

    private TestServer Server => database.Factory.Server;

    [SqlServerFact]
    public async Task Two_tabs_do_not_disconnect_the_member_and_reconnect_resumes_the_game()
    {
        var game = await CreateActiveGameAsync();
        var member = game.Users[1];

        await using var first = await ConnectGameAsync(member.Email!);
        await using var second = await ConnectGameAsync(member.Email!);
        await first.InvokeAsync("JoinGame", game.GameId);
        await second.InvokeAsync("JoinGame", game.GameId);

        await WaitUntilAsync(async () =>
        {
            await using var scope = database.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.PlayerConnections.CountAsync(connection =>
                connection.GameId == game.GameId && connection.UserId == member.Id && connection.ClosedAt == null) == 2;
        });

        await first.DisposeAsync();
        await WaitUntilAsync(async () =>
        {
            await using var scope = database.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.PlayerConnections.CountAsync(connection =>
                connection.GameId == game.GameId && connection.UserId == member.Id && connection.ClosedAt == null) == 1;
        });

        await using (var scope = database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == member.Id);
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.False(player.GraceUsed);
            Assert.Null(row.PauseStartedAt);
        }

        await second.DisposeAsync();
        await WaitUntilAsync(async () =>
        {
            await using var scope = database.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            return row.PauseStartedAt is not null;
        });

        await using (var scope = database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == member.Id);
            Assert.True(player.GraceUsed);
            Assert.NotNull(player.GraceUntil);
        }

        await using var third = await ConnectGameAsync(member.Email!);
        await third.InvokeAsync("JoinGame", game.GameId);

        await WaitUntilAsync(async () =>
        {
            await using var scope = database.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            return row.PauseStartedAt is null;
        });
    }

    [SqlServerFact]
    public async Task Another_account_cannot_join_the_game_hub()
    {
        var game = await CreateActiveGameAsync();
        var outsider = await database.CreateUserAsync("Outsider");

        await using var connection = await ConnectGameAsync(outsider.Email!);
        await Assert.ThrowsAnyAsync<HubException>(
            () => connection.InvokeAsync("JoinGame", game.GameId));
    }

    [SqlServerFact]
    public async Task Leave_applies_the_role_rule_and_is_idempotent()
    {
        var game = await CreateActiveGameAsync();

        string innocentId;
        string essentialId;
        await using (var scope = database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var players = await db.GamePlayers.AsNoTracking()
                .Where(player => player.GameId == game.GameId)
                .ToListAsync();
            innocentId = players.First(player => player.Role == GameRole.Innocent).UserId;
            essentialId = players.First(player => player.Role == GameRole.Criminal).UserId;
        }

        var innocent = game.Users.Single(user => user.Id == innocentId);
        var innocentClient = game.ClientByUserId[innocent.Id];
        using (var response = await AccountRequests.WriteAsync(
            innocentClient, HttpMethod.Post, $"/api/v1/games/{game.GameId:D}/leave"))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using (var replay = await AccountRequests.WriteAsync(
            innocentClient, HttpMethod.Post, $"/api/v1/games/{game.GameId:D}/leave"))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        }

        await using (var scope = database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == innocentId);
            Assert.Equal(GameStatus.Active, row.Status);
            Assert.NotNull(player.DepartedAt);
            Assert.False(player.IsActive);
        }

        var essential = game.Users.Single(user => user.Id == essentialId);
        using (var response = await AccountRequests.WriteAsync(
            game.ClientByUserId[essential.Id], HttpMethod.Post, $"/api/v1/games/{game.GameId:D}/leave"))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        await using (var scope = database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(GameStatus.Cancelled, row.Status);
            Assert.Equal(0, await db.ScoreEntries.CountAsync(entry => entry.GameId == game.GameId));
        }

        using (var terminal = await AccountRequests.WriteAsync(
            game.ClientByUserId[essential.Id], HttpMethod.Post, $"/api/v1/games/{game.GameId:D}/leave"))
        {
            Assert.Equal(HttpStatusCode.Conflict, terminal.StatusCode);
        }
    }

    [SqlServerFact]
    public async Task Leave_rejects_a_non_member()
    {
        var game = await CreateActiveGameAsync();
        var outsider = await database.CreateUserAsync("Outsider");
        var client = database.CreateClient();
        _clients.Add(client);
        await database.SignInAsync(client, outsider.Email!);

        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, $"/api/v1/games/{game.GameId:D}/leave");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<HubConnection> ConnectGameAsync(string email)
    {
        var session = await HubTestSession.SignInAsync(Server, email, Password);
        _sessions.Add(session);
        var connection = session.ConnectHub();
        await connection.StartAsync();
        return connection;
    }

    private async Task<ActiveGame> CreateActiveGameAsync()
    {
        await EnsureCaseLibraryAsync();

        var users = new List<AppUser>();
        var clientByUserId = new Dictionary<string, HttpClient>();

        var host = await database.CreateUserAsync("Host");
        var hostClient = database.CreateClient();
        _clients.Add(hostClient);
        await database.SignInAsync(hostClient, host.Email!);
        var roomJson = await database.CreateRoomAsync(hostClient, "en");
        var roomId = roomJson.GetProperty("roomId").GetGuid();
        var code = roomJson.GetProperty("code").GetString()!;

        users.Add(host);
        clientByUserId[host.Id] = hostClient;
        database.ConnectPresence(roomId, host.Id);

        for (var index = 1; index < 4; index++)
        {
            var user = await database.CreateUserAsync("Player " + index);
            var client = database.CreateClient();
            _clients.Add(client);
            await database.SignInAsync(client, user.Email!);
            await database.JoinAsync(client, code);
            users.Add(user);
            clientByUserId[user.Id] = client;
            database.ConnectPresence(roomId, user.Id);
        }

        foreach (var user in users)
            await database.ReadyAsync(clientByUserId[user.Id], roomId, true);

        using (var response = await database.StartAsync(hostClient, roomId, Guid.NewGuid()))
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        await database.ProcessAsync();

        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await db.Games.AsNoTracking()
            .Include(item => item.Players)
            .SingleAsync(item => item.RoomId == roomId);
        Assert.Equal(GameStatus.Active, game.Status);

        return new ActiveGame(game.Id, roomId, users, clientByUserId);
    }

    private async Task EnsureCaseLibraryAsync()
    {
        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.CaseTemplates.CountAsync() >= 5)
            return;

        var request = database.CreateBootstrapRequest();
        await scope.ServiceProvider.GetRequiredService<ICaseLibraryService>()
            .BootstrapAsync(request, database.AdminId);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + ExpectTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(100);
        }
        throw new TimeoutException("The expected database state was not reached.");
    }

    private sealed record ActiveGame(
        Guid GameId,
        Guid RoomId,
        IReadOnlyList<AppUser> Users,
        IReadOnlyDictionary<string, HttpClient> ClientByUserId);
}
