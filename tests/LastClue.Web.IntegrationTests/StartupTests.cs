using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

public sealed class StartupTests(StartupTestDatabase database) : IClassFixture<StartupTestDatabase>
{
    private static readonly string[] SortedFamilies =
    [
        "gallery-mask", "harbor-log", "last-ferry", "midnight-train", "silent-observatory"
    ];

    private bool _bootstrapped;

    public static IEnumerable<object[]> AllVariants()
    {
        for (var family = 0; family < SortedFamilies.Length; family++)
        {
            for (var players = 4; players <= 8; players++)
            {
                foreach (var language in new[] { "en", "ar" })
                    yield return [family, players, language];
            }
        }
    }

    [SqlServerFact]
    public async Task Start_rejects_a_non_host_a_not_ready_room_and_a_room_with_fewer_than_four_players()
    {
        var nonHostRoom = await CreateReadyRoomAsync(4, "en");
        using (var response = await database.StartAsync(nonHostRoom.Clients[1], nonHostRoom.RoomId, Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var notReadyRoom = await CreateReadyRoomAsync(4, "en", ready: false);
        using (var response = await database.StartAsync(notReadyRoom.HostClient, notReadyRoom.RoomId, Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var smallRoom = await CreateReadyRoomAsync(3, "en");
        using (var response = await database.StartAsync(smallRoom.HostClient, smallRoom.RoomId, Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [SqlServerFact]
    public async Task Start_creates_one_game_and_one_job_for_duplicate_and_concurrent_starts()
    {
        await EnsureBootstrappedAsync();
        var room = await CreateReadyRoomAsync(4, "en");

        StartResult first;
        StartResult second;
        using (var response = await database.StartAsync(room.HostClient, room.RoomId, Guid.NewGuid()))
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            first = await ReadStartAsync(response);
        }
        using (var response = await database.StartAsync(room.HostClient, room.RoomId, Guid.NewGuid()))
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            second = await ReadStartAsync(response);
        }

        Assert.Equal(first.GameId, second.GameId);
        Assert.Equal(first.JobId, second.JobId);

        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Games.CountAsync(game => game.RoomId == room.RoomId));
        Assert.Equal(1, await db.GenerationJobs.CountAsync(job => job.GameId == first.GameId));
        Assert.Equal(RoomStatus.Starting, (await db.Rooms.SingleAsync(item => item.Id == room.RoomId)).Status);
    }

    [SqlServerTheory]
    [MemberData(nameof(AllVariants))]
    public async Task Forced_outage_starts_every_family_size_and_language(int familyIndex, int players, string language)
    {
        await EnsureBootstrappedAsync();
        database.Random.Index = familyIndex;
        database.Provider.Next = ProviderResult.Fail(ProviderFailureKind.Outage, "test-outage");

        var room = await CreateReadyRoomAsync(players, language);
        var start = await StartAndProcessAsync(room);
        var (game, gameCase, gamePlayers) = await LoadGameAsync(start.GameId);

        Assert.Equal(GameStatus.Active, game.Status);
        Assert.NotNull(gameCase);
        Assert.Equal(CaseSource.Fallback, gameCase!.Source);
        Assert.Equal(CaseRules.DetectiveCount(players),
            gamePlayers.Count(player => player.Role == GameRole.Detective));
        Assert.Equal(1, gamePlayers.Count(player => player.Role == GameRole.Criminal));
        Assert.Equal(players - CaseRules.DetectiveCount(players) - 1,
            gamePlayers.Count(player => player.Role == GameRole.Innocent));
        Assert.Equal(gamePlayers.Count(player => player.Role != GameRole.Detective),
            gamePlayers.Where(player => player.Role != GameRole.Detective)
                .Select(player => player.CharacterKey).Distinct().Count());

        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var familyKey = await (
            from variant in db.CaseVariants.AsNoTracking()
            join version in db.CaseVersions.AsNoTracking() on variant.CaseVersionId equals version.Id
            join template in db.CaseTemplates.AsNoTracking() on version.TemplateId equals template.Id
            where variant.Id == gameCase.CaseVariantId
            select template.CaseKey).SingleAsync();
        Assert.Equal(SortedFamilies[familyIndex], familyKey);
    }

    [SqlServerFact]
    public async Task Invalid_AI_JSON_falls_back_to_the_local_library()
    {
        await EnsureBootstrappedAsync();
        database.Provider.Next = ProviderResult.Ok("{}");
        var room = await CreateReadyRoomAsync(4, "en");

        var start = await StartAndProcessAsync(room);
        var (game, gameCase, _) = await LoadGameAsync(start.GameId);

        Assert.Equal(GameStatus.Active, game.Status);
        Assert.Equal(CaseSource.Fallback, gameCase!.Source);
    }

    [SqlServerFact]
    public async Task A_departure_during_startup_returns_the_room_to_the_lobby_without_scores()
    {
        await EnsureBootstrappedAsync();
        var room = await CreateReadyRoomAsync(4, "en");
        StartResult start;
        using (var response = await database.StartAsync(room.HostClient, room.RoomId, Guid.NewGuid()))
            start = await ReadStartAsync(response);

        database.DisconnectPresence(room.RoomId, room.UserIds[1], room.Connections[room.UserIds[1]]);
        await database.ProcessAsync();

        var (game, gameCase, players) = await LoadGameAsync(start.GameId);
        Assert.Equal(GameStatus.Cancelled, game.Status);
        Assert.Null(gameCase);
        Assert.Empty(players);

        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roomRow = await db.Rooms.AsNoTracking().Include(item => item.Members).SingleAsync(item => item.Id == room.RoomId);
        Assert.Equal(RoomStatus.Lobby, roomRow.Status);
        Assert.All(roomRow.Members.Where(member => member.LeftAt == null), member => Assert.False(member.IsReady));
        Assert.False(await db.ScoreEntries.AnyAsync(entry => entry.GameId == start.GameId));
        Assert.False(await db.GameCases.AnyAsync(entry => entry.GameId == start.GameId));
    }

    [SqlServerFact]
    public async Task No_fallback_case_cancels_the_startup_and_returns_the_room_to_the_lobby()
    {
        await ClearLibraryAsync();
        var room = await CreateReadyRoomAsync(4, "en");
        var (gameId, _) = await InsertPendingStartupAsync(room);

        await database.ProcessAsync();

        var (game, gameCase, players) = await LoadGameAsync(gameId);
        Assert.Equal(GameStatus.Cancelled, game.Status);
        Assert.Null(gameCase);
        Assert.Empty(players);

        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roomRow = await db.Rooms.AsNoTracking().SingleAsync(item => item.Id == room.RoomId);
        Assert.Equal(RoomStatus.Lobby, roomRow.Status);
        Assert.False(await db.ScoreEntries.AnyAsync(entry => entry.GameId == gameId));
    }

    [SqlServerFact]
    public async Task Bootstrap_creates_five_families_and_rejects_a_second_call()
    {
        await ClearLibraryAsync();

        var result = await database.BootstrapAsync();
        Assert.Equal(new BootstrapResult(5, 50), result);

        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(5, await db.CaseTemplates.CountAsync());
        Assert.Equal(5, await db.CaseVersions.CountAsync());
        Assert.Equal(50, await db.CaseVariants.CountAsync());
        Assert.Equal(1, await db.AdminAudit.CountAsync(entry => entry.Action == "case-library-bootstrap"));

        await Assert.ThrowsAsync<DuplicateException>(() => database.BootstrapAsync());
    }

    [SqlServerFact]
    public async Task Bootstrap_rejects_an_invalid_variant_and_creates_nothing()
    {
        await ClearLibraryAsync();
        var request = database.CreateBootstrapRequest();
        request.Families[0].Variants[0] = request.Families[0].Variants[0] with { PayloadJson = "{}" };

        await using (var scope = database.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ICaseLibraryService>();
            await Assert.ThrowsAsync<ValidationException>(() =>
                service.BootstrapAsync(request, database.AdminId, CancellationToken.None));
        }

        await using var verify = database.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.CaseTemplates.AnyAsync());
        Assert.False(await db.CaseVariants.AnyAsync());
    }

    [SqlServerFact]
    public async Task Readiness_is_unhealthy_before_bootstrap_and_healthy_after_it()
    {
        await ClearLibraryAsync();
        using var client = database.CreateClient();

        using (var before = await client.GetAsync("/health/ready"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, before.StatusCode);

        await database.BootstrapAsync();

        using (var after = await client.GetAsync("/health/ready"))
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [SqlServerFact]
    public async Task State_endpoint_returns_only_the_authorized_view()
    {
        await EnsureBootstrappedAsync();
        var room = await CreateReadyRoomAsync(4, "en");
        var start = await StartAndProcessAsync(room);
        var (_, _, players) = await LoadGameAsync(start.GameId);

        foreach (var player in players)
        {
            var client = room.ClientByUserId[player.UserId];
            using var response = await client.GetAsync($"/api/v1/games/{start.GameId}/state");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadAsStringAsync();

            Assert.DoesNotContain("\"isCriminal\"", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"criminalKey\"", json, StringComparison.OrdinalIgnoreCase);

            if (player.Role == GameRole.Criminal)
            {
                Assert.Contains("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"script\"", json, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
                if (player.Role == GameRole.Detective)
                    Assert.DoesNotContain("\"script\"", json, StringComparison.OrdinalIgnoreCase);
                else
                    Assert.Contains("\"script\"", json, StringComparison.OrdinalIgnoreCase);
            }
        }

        using var adminClient = database.CreateClient();
        await database.SignInAsync(adminClient, StartupTestDatabase.AdminEmail);
        using var adminResponse = await adminClient.GetAsync($"/api/v1/games/{start.GameId}/state");
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        var adminJson = await adminResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"solution\"", adminJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"script\"", adminJson, StringComparison.OrdinalIgnoreCase);

        var outsider = await database.CreateUserAsync("Outsider");
        using var outsiderClient = database.CreateClient();
        await database.SignInAsync(outsiderClient, outsider.Email!);
        using var outsiderResponse = await outsiderClient.GetAsync($"/api/v1/games/{start.GameId}/state");
        Assert.Equal(HttpStatusCode.NotFound, outsiderResponse.StatusCode);
    }

    private async Task EnsureBootstrappedAsync()
    {
        if (_bootstrapped)
            return;

        await using (var scope = database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.CaseTemplates.AnyAsync())
            {
                _bootstrapped = true;
                return;
            }
        }

        await database.BootstrapAsync();
        _bootstrapped = true;
    }

    private async Task ClearLibraryAsync()
    {
        _bootstrapped = false;
        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Games started by earlier tests in this class keep a restricted reference to their variant.
        await db.GameCases.Where(gameCase => gameCase.CaseVariantId != null).ExecuteDeleteAsync();
        await db.CaseVariants.ExecuteDeleteAsync();
        await db.CaseVersions.ExecuteDeleteAsync();
        await db.CaseTemplates.ExecuteDeleteAsync();
        await db.AdminAudit.Where(entry => entry.Action == "case-library-bootstrap").ExecuteDeleteAsync();
    }

    /// <summary>
    /// P2-T5-06 (T03) — compares every response and stored event with the real secret texts:
    /// other players' scripts, unreleased clues and the solution never reach the wrong audience.
    /// </summary>
    [SqlServerFact]
    public async Task No_audience_receives_another_players_secrets_over_rest_or_events()
    {
        await EnsureBootstrappedAsync();
        var room = await CreateReadyRoomAsync(5, "ar");
        var start = await StartAndProcessAsync(room);
        var (game, gameCase, players) = await LoadGameAsync(start.GameId);
        Assert.NotNull(gameCase);
        var solution = JsonDocument.Parse(gameCase.PayloadJson).RootElement.GetProperty("solution").GetString()!;
        var hiddenClues = game.Clues.Where(clue => clue.ReleasedAt is null).Select(clue => clue.Body).ToArray();
        Assert.NotEmpty(hiddenClues);

        foreach (var player in players)
        {
            var client = room.ClientByUserId[player.UserId];
            var stateJson = await client.GetStringAsync($"/api/v1/games/{start.GameId}/state");
            var state = Text(stateJson);
            foreach (var other in players.Where(other => other.UserId != player.UserId && other.PrivateScript.Length > 0))
                Assert.DoesNotContain(other.PrivateScript, state, StringComparison.Ordinal);
            // The criminal may read the solution, which quotes the evidence, so look past it.
            // Its character names are swapped for player names, so skip the field, not the stored text.
            var withoutSolution = player.Role == GameRole.Criminal ? Text(stateJson, skipSolution: true) : state;
            foreach (var clue in hiddenClues)
                Assert.DoesNotContain(clue, withoutSolution, StringComparison.Ordinal);
            if (player.Role != GameRole.Criminal)
                Assert.DoesNotContain(solution, state, StringComparison.Ordinal);

            // The result, with the solution, opens only after the game ends.
            using var result = await client.GetAsync($"/api/v1/games/{start.GameId}/result");
            Assert.NotEqual(HttpStatusCode.OK, result.StatusCode);
        }

        // A player from another room and a signed-in stranger see nothing of this game.
        var otherRoom = await CreateReadyRoomAsync(4, "en", ready: false);
        foreach (var client in new[] { otherRoom.HostClient, await StrangerAsync() })
        {
            foreach (var path in new[] { "state", "result" })
            {
                using var response = await client.GetAsync($"/api/v1/games/{start.GameId}/{path}");
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        // Public events go to every member, so they may carry no private text at all.
        await using var scope = database.CreateScope();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.AsNoTracking()
            .Where(message => message.GameId == start.GameId || message.RoomId == room.RoomId).ToListAsync();
        Assert.NotEmpty(events);
        foreach (var message in events.Where(message => message.Audience == OutboxAudience.Public))
        {
            foreach (var secret in players.Select(player => player.PrivateScript).Where(text => text.Length > 0).Concat(hiddenClues).Append(solution))
                Assert.DoesNotContain(secret, Text(message.PayloadJson), StringComparison.Ordinal);
        }

        // JSON escapes non-ASCII text, so compare against the decoded string values.
        static string Text(string json, bool skipSolution = false)
        {
            var values = new List<string>();
            Collect(JsonDocument.Parse(json).RootElement);
            return string.Join(Environment.NewLine, values);

            void Collect(JsonElement element)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.String: values.Add(element.GetString()!); break;
                    case JsonValueKind.Object:
                        foreach (var property in element.EnumerateObject())
                            if (!skipSolution || property.Name != "solution")
                                Collect(property.Value);
                        break;
                    case JsonValueKind.Array: foreach (var item in element.EnumerateArray()) Collect(item); break;
                }
            }
        }

        async Task<HttpClient> StrangerAsync()
        {
            var stranger = await database.CreateUserAsync("Stranger");
            var client = database.CreateClient();
            await database.SignInAsync(client, stranger.Email!);
            return client;
        }
    }

    private async Task<ReadyRoom> CreateReadyRoomAsync(int players, string language, bool ready = true)
    {
        var clients = new List<HttpClient>();
        var clientByUserId = new Dictionary<string, HttpClient>();
        var userIds = new List<string>();
        var connections = new Dictionary<string, string>();

        var host = await database.CreateUserAsync("Host");
        var hostClient = database.CreateClient();
        clients.Add(hostClient);
        await database.SignInAsync(hostClient, host.Email!);
        var roomJson = await database.CreateRoomAsync(hostClient, language);
        var roomId = roomJson.GetProperty("roomId").GetGuid();
        var code = roomJson.GetProperty("code").GetString()!;

        clientByUserId[host.Id] = hostClient;
        userIds.Add(host.Id);
        connections[host.Id] = database.ConnectPresence(roomId, host.Id);

        for (var index = 1; index < players; index++)
        {
            var user = await database.CreateUserAsync("Player " + index);
            var client = database.CreateClient();
            clients.Add(client);
            await database.SignInAsync(client, user.Email!);
            await database.JoinAsync(client, code);
            clientByUserId[user.Id] = client;
            userIds.Add(user.Id);
            connections[user.Id] = database.ConnectPresence(roomId, user.Id);
        }

        if (ready)
        {
            foreach (var user in clientByUserId)
                await database.ReadyAsync(user.Value, roomId, true);
        }

        return new ReadyRoom(roomId, host.Id, hostClient, clients, clientByUserId, userIds, connections);
    }

    private async Task<StartResult> StartAndProcessAsync(ReadyRoom room)
    {
        StartResult start;
        using (var response = await database.StartAsync(room.HostClient, room.RoomId, Guid.NewGuid()))
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            start = await ReadStartAsync(response);
        }

        await database.ProcessAsync();
        return start;
    }

    private static async Task<StartResult> ReadStartAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new StartResult(
            body.GetProperty("gameId").GetGuid(),
            body.GetProperty("jobId").GetGuid(),
            body.GetProperty("status").GetString()!);
    }

    private async Task<(Game Game, GameCase? Case, IReadOnlyList<GamePlayer> Players)> LoadGameAsync(Guid gameId)
    {
        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await db.Games.AsNoTracking()
            .Include(item => item.Players)
            .Include(item => item.Clues)
            .SingleAsync(item => item.Id == gameId);
        var gameCase = await db.GameCases.AsNoTracking().SingleOrDefaultAsync(item => item.GameId == gameId);
        return (game, gameCase, game.Players.ToArray());
    }

    private async Task<(Guid GameId, Guid JobId)> InsertPendingStartupAsync(ReadyRoom room)
    {
        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = await db.SettingsVersions.AsNoTracking().OrderByDescending(item => item.VersionNo).FirstAsync();

        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.RoomId,
            Number = 1,
            Status = GameStatus.Starting,
            Round = 1,
            Phase = Phase.Briefing,
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = 1,
            CreatedAt = DateTime.UtcNow
        };
        var job = new GenerationJob
        {
            Id = Guid.NewGuid(),
            GameId = game.Id,
            RequestId = Guid.NewGuid(),
            Status = JobStatus.Pending,
            DeadlineAt = DateTime.UtcNow.AddSeconds(20),
            Attempts = 0,
            AiWaitMs = 0,
            LocalLoadMs = 0
        };

        var roomRow = await db.Rooms.SingleAsync(item => item.Id == room.RoomId);
        roomRow.Status = RoomStatus.Starting;
        db.Games.Add(game);
        db.GenerationJobs.Add(job);
        await db.SaveChangesAsync();
        return (game.Id, job.Id);
    }

    private sealed record ReadyRoom(
        Guid RoomId,
        string HostUserId,
        HttpClient HostClient,
        List<HttpClient> Clients,
        Dictionary<string, HttpClient> ClientByUserId,
        List<string> UserIds,
        Dictionary<string, string> Connections);
}
