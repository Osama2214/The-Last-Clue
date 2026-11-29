using System.Text.RegularExpressions;
using LastClue.Application.Domain;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LastClue.UI.Tests;

/// <summary>
/// P2-T2-09 — the result screen shows the terminal outcome, the solution and every player's score
/// breakdown. The seeded game is the document's first worked example: one wrong arrest and a
/// round-two catch give each detective seven points.
/// </summary>
public sealed class ResultBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const int ExpectTimeoutMs = 30_000;

    private readonly BrowserApplication _app;
    private readonly List<IBrowserContext> _contexts = [];

    public ResultBrowserTests(BrowserApplication app) => _app = app;

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
            await context.CloseAsync();
    }

    [BrowserFact]
    public async Task Result_shows_the_solution_and_the_document_detective_score()
    {
        var (page, email) = await NewAuthenticatedPageAsync("Result Detective");
        var detectiveId = await UserIdAsync(email);
        var gameId = await SeedCompletedGameAsync(detectiveId);

        await page.GotoAsync(BaseUrl + "/games/" + gameId + "/result");

        await Expect(page.Locator("[data-testid='result']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='result-outcome']")).ToHaveTextAsync("Detectives win",
            new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='result-solution']")).ToContainTextAsync("hinge pin",
            new() { Timeout = ExpectTimeoutMs });

        var row = page.Locator("[data-testid='result-player'][data-user-id='" + detectiveId + "']");
        await Expect(row.Locator("[data-testid='result-total']")).ToHaveTextAsync("+7",
            new() { Timeout = ExpectTimeoutMs });
        var entries = row.Locator("[data-testid='result-score-entry']");
        await Expect(entries).ToHaveCountAsync(2, new() { Timeout = ExpectTimeoutMs });
        await Expect(entries.Nth(0)).ToContainTextAsync("Round 1 wrong arrest", new() { Timeout = ExpectTimeoutMs });
        await Expect(entries.Nth(1)).ToContainTextAsync("Round 2 catch", new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='result-back-lobby']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
    }

    private async Task<Guid> SeedCompletedGameAsync(string detectiveId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var innocent = NewUser("innocent");
        var criminal = NewUser("criminal");
        var arrested = NewUser("arrested");
        db.Users.AddRange(innocent, criminal, arrested);

        var settings = await db.SettingsVersions.AsNoTracking().OrderBy(version => version.VersionNo).FirstAsync();
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = "r-" + Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Lobby,
            HostUserId = detectiveId,
            CreatedAt = now,
            StateVersion = 1
        };
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.Id,
            Number = 1,
            Status = GameStatus.Completed,
            Round = 2,
            Phase = Phase.Accusation,
            PhaseEndsAt = null,
            AccusationsUsed = 2,
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = 10,
            CreatedAt = now,
            CompletedAt = now,
            Outcome = Outcome.DetectivesWin
        };

        db.Rooms.Add(room);
        db.Games.Add(game);
        db.GamePlayers.AddRange(
            Player(game.Id, detectiveId, GameRole.Detective, null),
            Player(game.Id, innocent.Id, GameRole.Innocent, "curator"),
            Player(game.Id, criminal.Id, GameRole.Criminal, "archivist"),
            Player(game.Id, arrested.Id, GameRole.Innocent, "technician", arrested: true));
        db.GameCases.Add(new GameCase
        {
            GameId = game.Id,
            CaseVariantId = null,
            Source = CaseSource.AI,
            PayloadJson = CaseJson,
            SnapshotHash = new string('a', 64)
        });
        db.ScoreEntries.AddRange(
            Entry(game.Id, detectiveId, "arrest-r1-innocent", -8, now),
            Entry(game.Id, detectiveId, "arrest-r2-criminal", 15, now),
            Entry(game.Id, innocent.Id, "arrest-r2-criminal", 3, now),
            Entry(game.Id, criminal.Id, "arrest-r1-innocent", 10, now),
            Entry(game.Id, criminal.Id, "arrest-r2-criminal", -5, now),
            Entry(game.Id, arrested.Id, "arrest-r1-innocent", -5, now));
        await db.SaveChangesAsync();

        return game.Id;
    }

    private async Task<string> UserIdAsync(string email)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Users.AsNoTracking().SingleAsync(user => user.Email == email)).Id;
    }

    private async Task<(IPage Page, string Email)> NewAuthenticatedPageAsync(string displayName)
    {
        var context = await _app.Browser.NewContextAsync();
        _contexts.Add(context);

        var email = $"result-{Guid.NewGuid():N}@example.test";
        var home = await context.APIRequest.GetAsync(BaseUrl + "/");
        var html = await home.TextAsync();
        var headers = new Dictionary<string, string>();
        var token = ExtractAntiforgeryToken(html);
        if (token is not null)
            headers["RequestVerificationToken"] = token;

        var register = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/register",
            new() { DataObject = new { email, password = BrowserApplication.Password, displayName }, Headers = headers });
        Assert.True(register.Ok, $"Register failed ({register.Status}): {await register.TextAsync()}");

        var login = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/login",
            new() { DataObject = new { email, password = BrowserApplication.Password }, Headers = headers });
        Assert.True(login.Ok, $"Login failed ({login.Status}): {await login.TextAsync()}");

        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/");
        await Expect(page.Locator("[data-testid='create-submit']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        return (page, email);
    }

    private static string? ExtractAntiforgeryToken(string html)
    {
        foreach (Match tag in Regex.Matches(html, "<meta\\b[^>]*>", RegexOptions.IgnoreCase))
        {
            string? name = null;
            string? content = null;
            foreach (Match attribute in Regex.Matches(tag.Value, "([a-zA-Z-]+)\\s*=\\s*[\"']([^\"']*)[\"']"))
            {
                if (attribute.Groups[1].Value.Equals("name", StringComparison.OrdinalIgnoreCase))
                    name = attribute.Groups[2].Value;
                if (attribute.Groups[1].Value.Equals("content", StringComparison.OrdinalIgnoreCase))
                    content = attribute.Groups[2].Value;
            }

            if (name is not null && name.Equals("csrf-token", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(content))
                return content;
        }

        return null;
    }

    private static GamePlayer Player(Guid gameId, string userId, GameRole role, string? characterKey, bool arrested = false) =>
        new()
        {
            GameId = gameId,
            UserId = userId,
            Role = role,
            CharacterKey = characterKey,
            PrivateScript = "script",
            IsActive = true,
            IsArrested = arrested
        };

    private static ScoreEntry Entry(Guid gameId, string userId, string eventKey, int delta, DateTime completedAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            GameId = gameId,
            UserId = userId,
            EventKey = eventKey,
            Delta = delta,
            CompletedAt = completedAt
        };

    private static AppUser NewUser(string name) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserName = name + "-" + Guid.NewGuid().ToString("N"),
        Email = name + "-" + Guid.NewGuid().ToString("N") + "@example.test",
        DisplayName = name,
        AvatarSeed = name,
        CreatedAt = DateTime.UtcNow
    };

    private const string CaseJson = """
        {
          "language": "en",
          "playerCount": 4,
          "briefing": "The harbor log disappeared from a locked case.",
          "characters": [
            { "key": "curator", "name": "Nadia", "roleDescription": "Curator" },
            { "key": "technician", "name": "Karim", "roleDescription": "Technician" },
            { "key": "archivist", "name": "Lina", "roleDescription": "Archivist" }
          ],
          "criminalKey": "archivist",
          "scripts": {
            "curator": "You locked the case.",
            "technician": "You repaired the west entrance.",
            "archivist": "You removed the hinge pin."
          },
          "timeline": [
            { "time": "08:35", "event": "The curator locks the case." },
            { "time": "08:42", "event": "The archivist lifts the lid." }
          ],
          "solution": "Lina used the loose hinge pin to open the case without breaking the lock.",
          "clues": [
            { "key": "sealed-key", "round": 1, "audience": "Public", "body": "The key seal is intact." },
            { "key": "hinge-mark", "round": 2, "audience": "Detectives", "body": "A fresh scrape crosses the hinge pin." },
            { "key": "trolley-record", "round": 3, "audience": "Public", "body": "The trolley record places Lina at the case." }
          ]
        }
        """;
}
