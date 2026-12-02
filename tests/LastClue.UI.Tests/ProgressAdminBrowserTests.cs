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
/// P2-T4-05 and P2-T4-09 — the profile and leaderboard screens, and the admin screens: a new
/// account sees empty states, a finished game updates the profile, players never see the admin
/// link, and an admin blocks a user and publishes a settings version.
/// </summary>
public sealed class ProgressAdminBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const int ExpectTimeoutMs = 30_000;
    private const string AdminEmail = "admin@example.test";

    private readonly BrowserApplication _app;
    private readonly List<IBrowserContext> _contexts = [];

    public ProgressAdminBrowserTests(BrowserApplication app) => _app = app;

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
            await context.CloseAsync();
    }

    [BrowserFact]
    public async Task A_new_player_sees_empty_states_then_a_finished_game_updates_the_profile()
    {
        var (page, email) = await NewAuthenticatedPageAsync("Progress Player", register: true);
        await Expect(page.Locator("[data-testid='nav-admin']")).ToHaveCountAsync(0);

        await page.Locator("[data-testid='nav-profile']").ClickAsync();
        await Expect(page.Locator("[data-testid='profile-page']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='profile-points']")).ToHaveTextAsync("0");
        await Expect(page.Locator("[data-testid='history-empty']")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-testid='achievements-empty']")).ToBeVisibleAsync();

        var userId = await UserIdAsync(email);
        var gameId = await SeedCompletedGameAsync(userId, 12);
        await page.ReloadAsync();

        await Expect(page.Locator("[data-testid='profile-points']")).ToHaveTextAsync("12", new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='profile-games']")).ToHaveTextAsync("1");
        var row = page.Locator("[data-testid='history-row']");
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row.Locator("a[href='/games/" + gameId + "/result']")).ToHaveCountAsync(1);

        await page.Locator("[data-testid='nav-leaderboard']").ClickAsync();
        await Expect(page.Locator("[data-testid='week-label']")).ToContainTextAsync("UTC", new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='leaderboard-row'][aria-current='true']")).ToContainTextAsync("12");
        await page.Locator("[data-testid='period-overall']").ClickAsync();
        await Expect(page.Locator("[data-testid='week-label']")).ToHaveCountAsync(0, new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='leaderboard-row'][aria-current='true']")).ToContainTextAsync("12");

        var adminPage = await page.GotoAsync(BaseUrl + "/admin/users");
        Assert.NotEqual(200, adminPage!.Status);
    }

    [BrowserFact]
    public async Task An_admin_blocks_a_user_and_publishes_a_settings_version()
    {
        var (_, targetEmail) = await NewAuthenticatedPageAsync("Block Target", register: true);
        var (page, _) = await NewAuthenticatedPageAsync("Admin", register: false, email: AdminEmail);

        await page.Locator("[data-testid='nav-admin']").ClickAsync();
        var row = page.Locator("[data-testid='admin-user-row'][data-user-email='" + targetEmail + "']");
        await Expect(row).ToContainTextAsync("Active", new() { Timeout = ExpectTimeoutMs });
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await row.GetByRole(AriaRole.Button, new() { Name = "Block" }).ClickAsync();
        await Expect(row).ToContainTextAsync("Blocked", new() { Timeout = ExpectTimeoutMs });

        await page.GotoAsync(BaseUrl + "/admin/settings");
        var version = page.Locator("[data-testid='settings-version'] strong");
        var before = int.Parse(await version.InnerTextAsync());
        var field = page.Locator("[data-testid='settings-json']");

        await field.FillAsync("{ not json");
        await page.Locator("[data-testid='settings-save']").ClickAsync();
        await Expect(page.Locator("#settings-error")).ToHaveTextAsync("This is not valid JSON.");

        await page.ReloadAsync();
        var json = await field.InputValueAsync();
        await field.FillAsync(Regex.Replace(json, "\"briefing\"\\s*:\\s*\\d+", "\"briefing\": 45"));
        await page.Locator("[data-testid='settings-save']").ClickAsync();
        await Expect(version).ToHaveTextAsync((before + 1).ToString(), new() { Timeout = ExpectTimeoutMs });

        await page.GotoAsync(BaseUrl + "/admin/audit");
        await Expect(page.Locator("[data-testid='admin-audit']")).ToContainTextAsync("settings-publish",
            new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='admin-audit']")).ToContainTextAsync("user-block");
    }

    private async Task<Guid> SeedCompletedGameAsync(string userId, int points)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var settings = await db.SettingsVersions.AsNoTracking().OrderBy(version => version.VersionNo).FirstAsync();
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = "p-" + Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Lobby,
            HostUserId = userId,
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
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = 10,
            CreatedAt = now,
            CompletedAt = now,
            Outcome = Outcome.DetectivesWin
        };
        db.Rooms.Add(room);
        db.Games.Add(game);
        db.GamePlayers.Add(new GamePlayer
        {
            GameId = game.Id,
            UserId = userId,
            Role = GameRole.Detective,
            PrivateScript = "script",
            IsActive = true
        });
        db.ScoreEntries.Add(new ScoreEntry
        {
            Id = Guid.NewGuid(),
            GameId = game.Id,
            UserId = userId,
            EventKey = "arrest-r2-criminal",
            Delta = points,
            CompletedAt = now
        });
        await db.SaveChangesAsync();
        return game.Id;
    }

    private async Task<string> UserIdAsync(string email)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Users.AsNoTracking().SingleAsync(user => user.Email == email)).Id;
    }

    private async Task<(IPage Page, string Email)> NewAuthenticatedPageAsync(
        string displayName, bool register, string? email = null)
    {
        var context = await _app.Browser.NewContextAsync();
        _contexts.Add(context);

        email ??= $"progress-{Guid.NewGuid():N}@example.test";
        var home = await context.APIRequest.GetAsync(BaseUrl + "/");
        var headers = new Dictionary<string, string>();
        var token = Regex.Match(await home.TextAsync(), "<meta name=\"csrf-token\" content=\"([^\"]+)\"");
        if (token.Success)
            headers["X-CSRF-TOKEN"] = System.Net.WebUtility.HtmlDecode(token.Groups[1].Value);

        if (register)
        {
            var registered = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/register",
                new() { DataObject = new { email, password = BrowserApplication.Password, displayName }, Headers = headers });
            Assert.True(registered.Ok, $"Register failed ({registered.Status}): {await registered.TextAsync()}");
        }

        var login = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/login",
            new() { DataObject = new { email, password = BrowserApplication.Password }, Headers = headers });
        Assert.True(login.Ok, $"Login failed ({login.Status}): {await login.TextAsync()}");

        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/");
        await Expect(page.Locator("[data-testid='nav-profile']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        return (page, email);
    }
}
