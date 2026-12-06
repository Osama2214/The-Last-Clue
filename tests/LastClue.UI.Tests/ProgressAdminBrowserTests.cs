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
/// P2-T4-05 and P2-T4-09 — the profile screen, and the admin screens: a new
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
    public async Task A_new_player_sees_empty_states_then_a_played_game_updates_the_profile()
    {
        var (host, hostEmail) = await NewAuthenticatedPageAsync("Progress Host", register: true);
        await Expect(host.Locator("[data-testid='nav-admin']")).ToHaveCountAsync(0);

        await host.Locator("[data-testid='nav-profile']").ClickAsync();
        await Expect(host.Locator("[data-testid='profile-page']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        await Expect(host.Locator("[data-testid='profile-points']")).ToHaveTextAsync("0");
        await Expect(host.Locator("[data-testid='history-empty']")).ToBeVisibleAsync();
        // The profile lists every achievement, all still locked for a new player.
        await Expect(host.Locator("[data-testid='achievements']")).ToBeVisibleAsync();
        await Expect(host.Locator("[data-testid='achievements'] li.is-earned")).ToHaveCountAsync(0);

        // Play a real game: four players start it from the lobby and the detectives catch the
        // criminal from the game screen. Only the phase clock is moved forward by the test.
        var code = await CreateRoomAsync(host);
        var players = new List<IPage> { host };
        var emails = new List<string> { hostEmail };
        for (var index = 1; index < 4; index++)
        {
            var (page, email) = await NewAuthenticatedPageAsync("Progress Player " + index, register: true);
            await JoinByCodeAsync(page, code);
            players.Add(page);
            emails.Add(email);
        }

        foreach (var page in players)
            await ReadyAsync(page);
        await Expect(host.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        await host.Locator("[data-testid='start-btn']").ClickAsync();
        await host.WaitForURLAsync(new Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        var gameId = Guid.Parse(Regex.Match(host.Url, "/games/([0-9a-fA-F-]{36})").Groups[1].Value);
        await WaitForStatusAsync(gameId, GameStatus.Active);
        await SetAccusationPhaseAsync(gameId);

        var criminalId = await CriminalIdAsync(gameId);
        for (var index = 0; index < players.Count; index++)
        {
            if (await RoleAsync(players[index], gameId) != "Detective")
                continue;
            var detective = await RefreshAsync(players[index], gameId);
            players[index] = detective;
            await Expect(detective.Locator("[data-testid='vote-form']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
            await detective.Locator("[data-testid='vote-target']").SelectOptionAsync(criminalId);
            await detective.Locator("[data-testid='vote-submit']").ClickAsync();
            // The last detective's vote resolves the accusation; the page then opens the result.
            var detectiveId = await UserIdAsync(emails[index]);
            await WaitForVoteAsync(gameId, detectiveId);
            if (await StatusAsync(gameId) == GameStatus.Completed)
            {
                await detective.WaitForURLAsync(new Regex("/games/[0-9a-fA-F-]{36}/result"),
                    new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
                break;
            }
        }

        await WaitForStatusAsync(gameId, GameStatus.Completed);
        var expected = await PointsAsync(gameId, await UserIdAsync(hostEmail));

        var profile = await host.Context.NewPageAsync();
        await profile.GotoAsync(BaseUrl + "/profile");
        await Expect(profile.Locator("[data-testid='profile-points']")).ToHaveTextAsync(expected.ToString(),
            new() { Timeout = ExpectTimeoutMs });
        await Expect(profile.Locator("[data-testid='profile-games']")).ToHaveTextAsync("1");
        var row = profile.Locator("[data-testid='history-row']");
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row.Locator("a[href='/games/" + gameId + "/result']")).ToHaveCountAsync(1);
        await Expect(profile.Locator("[data-testid='achievements']")).ToContainTextAsync("First Case",
            new() { Timeout = ExpectTimeoutMs });

        var adminPage = await profile.GotoAsync(BaseUrl + "/admin/users");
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
        var briefing = page.Locator("[data-setting='phaseSeconds.briefing']");
        var briefingError = page.Locator("[data-field-error='phaseSeconds.briefing']");

        await briefing.FillAsync("");
        await page.Locator("[data-testid='settings-save']").ClickAsync();
        await Expect(briefingError).ToHaveTextAsync("Enter a whole number.");

        // The server rule is reported next to the field that broke it.
        await briefing.FillAsync("-5");
        await page.Locator("[data-testid='settings-save']").ClickAsync();
        await Expect(briefingError).ToHaveTextAsync("Phase durations must be positive.", new() { Timeout = ExpectTimeoutMs });
        await Expect(briefing).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(version).ToHaveTextAsync(before.ToString());

        var ranks = page.Locator("[data-testid='settings-ranks'] [data-setting-row]");
        await ranks.Nth(1).Locator("[data-item='minPoints']").FillAsync("0");
        await briefing.FillAsync("45");
        await page.Locator("[data-testid='settings-save']").ClickAsync();
        await Expect(page.Locator("[data-field-error='ranks[1].minPoints']"))
            .ToHaveTextAsync("Rank thresholds must be strictly ascending.", new() { Timeout = ExpectTimeoutMs });

        await ranks.Nth(1).Locator("[data-item='minPoints']").FillAsync("50");
        await page.Locator("[data-add-row='ranks']").ClickAsync();
        await ranks.Last.Locator("[data-item='code']").FillAsync("legend");
        await ranks.Last.Locator("[data-item='name']").FillAsync("Legend");
        await ranks.Last.Locator("[data-item='minPoints']").FillAsync("1000");
        await page.Locator("[data-testid='settings-save']").ClickAsync();
        await Expect(version).ToHaveTextAsync((before + 1).ToString(), new() { Timeout = ExpectTimeoutMs });
        await Expect(briefing).ToHaveValueAsync("45");
        await Expect(ranks.Last.Locator("[data-item='code']")).ToHaveValueAsync("legend");

        await page.GotoAsync(BaseUrl + "/admin/cases");
        var caseKey = "ui-" + Guid.NewGuid().ToString("N")[..8];
        await page.Locator("[data-testid='new-family'] summary").ClickAsync();
        await page.Locator("[data-testid='new-family-key']").FillAsync("Bad Key");
        await page.Locator("[data-testid='new-family-title']").FillAsync("Browser family");
        await page.Locator("[data-testid='new-family-save']").ClickAsync();
        await Expect(page.Locator("[data-field-error='caseKey']")).ToHaveTextAsync(
            "Use 2-49 lowercase letters, digits or dashes.", new() { Timeout = ExpectTimeoutMs });
        await page.Locator("[data-testid='new-family-key']").FillAsync(caseKey);
        await page.Locator("[data-testid='new-family-save']").ClickAsync();
        var family = page.Locator("[data-testid='case-family'][data-case-key='" + caseKey + "']");
        await Expect(family).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });

        await family.Locator("details summary").First.ClickAsync();
        await family.Locator("[data-testid='new-version-files']").SetInputFilesAsync(new FilePayload
        {
            Name = "en-4.json",
            MimeType = "application/json",
            Buffer = System.Text.Encoding.UTF8.GetBytes("{\"language\":\"en\",\"playerCount\":4}")
        });
        await family.Locator("[data-testid='new-version-save']").ClickAsync();
        var draft = family.Locator("[data-testid='case-version']");
        await Expect(draft.Locator("[data-testid='case-version-status']")).ToHaveTextAsync("Draft",
            new() { Timeout = ExpectTimeoutMs });
        await draft.GetByRole(AriaRole.Button, new() { Name = "Validate" }).ClickAsync();
        await Expect(draft.Locator("[data-validation-issues]")).ToContainTextAsync("4 players / en",
            new() { Timeout = ExpectTimeoutMs });

        await page.GotoAsync(BaseUrl + "/admin/audit");
        await Expect(page.Locator("[data-testid='admin-audit']")).ToContainTextAsync("settings-publish",
            new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='admin-audit']")).ToContainTextAsync("user-block");
        await Expect(page.Locator("[data-testid='admin-audit']")).ToContainTextAsync("case-family-create");
    }

    private async Task WaitForStatusAsync(Guid gameId, GameStatus expected)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var status = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games
                .Where(game => game.Id == gameId).Select(game => game.Status).SingleAsync();
            if (status == expected)
                return;
            // An accusation now opens a trial; skip its discussion and voting timers so the verdict lands.
            if (expected == GameStatus.Completed)
                await ExpireOpenTrialAsync(gameId);
            await Task.Delay(100);
        }

        throw new TimeoutException($"The game did not reach {expected}.");
    }

    private async Task ExpireOpenTrialAsync(Guid gameId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.AccusationTrials.AnyAsync(trial => trial.GameId == gameId && trial.Stage != TrialStage.Closed))
            return;
        // Write directly: the running app's phase timer then moves the trial on.
        await db.Games.Where(game => game.Id == gameId && game.PhaseEndsAt > DateTime.UtcNow)
            .ExecuteUpdateAsync(set => set.SetProperty(game => game.PhaseEndsAt, DateTime.UtcNow.AddSeconds(-1)));
    }

    private async Task WaitForVoteAsync(Guid gameId, string detectiveId)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccusationVotes
                    .AnyAsync(vote => vote.GameId == gameId && vote.DetectiveId == detectiveId))
                return;
            await Task.Delay(100);
        }

        throw new TimeoutException("The vote was not recorded.");
    }

    private async Task<GameStatus> StatusAsync(Guid gameId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games
            .Where(game => game.Id == gameId).Select(game => game.Status).SingleAsync();
    }

    private async Task SetAccusationPhaseAsync(Guid gameId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        // Write directly: the running app may update the game at the same time.
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games
            .Where(game => game.Id == gameId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(game => game.Round, (byte)1)
                .SetProperty(game => game.Phase, Phase.Accusation)
                .SetProperty(game => game.PhaseEndsAt, DateTime.UtcNow.AddMinutes(5)));
    }

    private async Task<string> CriminalIdAsync(Guid gameId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().GamePlayers
            .Where(player => player.GameId == gameId && player.Role == GameRole.Criminal)
            .Select(player => player.UserId).SingleAsync();
    }

    private async Task<long> PointsAsync(Guid gameId, string userId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().ScoreEntries
            .Where(entry => entry.GameId == gameId && entry.UserId == userId)
            .SumAsync(entry => (long)entry.Delta);
    }

    private async Task<string?> RoleAsync(IPage page, Guid gameId)
    {
        var response = await page.APIRequest.GetAsync(BaseUrl + "/api/v1/games/" + gameId + "/state");
        using var document = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
        return document.RootElement.TryGetProperty("myPrivateView", out var view)
            && view.ValueKind == System.Text.Json.JsonValueKind.Object
            ? view.GetProperty("role").GetString()
            : null;
    }

    // A reload drops the page's only game connection, so open the fresh tab first and close
    // the old one once the new one is live (each player has one reconnect grace per game).
    private async Task<IPage> RefreshAsync(IPage page, Guid gameId)
    {
        var fresh = await page.Context.NewPageAsync();
        await fresh.GotoAsync(BaseUrl + "/games/" + gameId);
        await Expect(fresh.Locator("[data-testid='game-hub-state']")).ToHaveTextAsync("Live",
            new() { Timeout = ExpectTimeoutMs });
        await page.CloseAsync();
        return fresh;
    }

    private async Task<string> CreateRoomAsync(IPage host)
    {
        await host.GotoAsync(BaseUrl + "/");
        await host.Locator("[data-testid='create-language']").SelectOptionAsync("en");
        await host.Locator("[data-testid='create-submit']").ClickAsync();
        await host.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        await Expect(host.Locator("[data-testid='room-code']")).ToHaveTextAsync(
            new Regex("^[A-Z0-9]{4,12}$"), new() { Timeout = ExpectTimeoutMs });
        return (await host.Locator("[data-testid='room-code']").TextContentAsync())!.Trim();
    }

    private async Task JoinByCodeAsync(IPage page, string code)
    {
        await page.GotoAsync(BaseUrl + "/");
        await page.Locator("[data-testid='join-code']").FillAsync(code);
        await page.Locator("[data-testid='join-submit']").ClickAsync();
        await page.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        await Expect(page.Locator("[data-testid='lobby']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
    }

    private async Task ReadyAsync(IPage page)
    {
        await Expect(page.Locator("[data-testid='ready-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        await page.Locator("[data-testid='ready-btn']").ClickAsync();
        await Expect(page.Locator("[data-testid='ready-btn']")).ToHaveAttributeAsync("aria-pressed", "true",
            new() { Timeout = ExpectTimeoutMs });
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
