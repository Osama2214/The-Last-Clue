using System.Text.RegularExpressions;
using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LastClue.UI.Tests;

/// <summary>
/// Shared steps for browser tests that play a real game: players in their own browser contexts,
/// a room started from the lobby, and phase changes written straight to the database.
/// </summary>
internal sealed class BrowserGameDriver(BrowserApplication app) : IAsyncDisposable
{
    public const int ExpectTimeoutMs = 30_000;

    private readonly BrowserApplication _app = app;
    private readonly List<IBrowserContext> _contexts = [];

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public async ValueTask DisposeAsync()
    {
        foreach (var context in _contexts)
            await context.CloseAsync();
    }

    /// <summary>Registers and signs in players, opens a room, readies everyone and starts the game.</summary>
    public async Task<(List<(IPage Page, string Email)> Players, Guid GameId)> StartGameAsync(
        IReadOnlyList<string> names, string language, int width, int height)
    {
        var players = new List<(IPage Page, string Email)>();
        foreach (var name in names)
            players.Add(await NewPlayerAsync(name, language, width, height));
        var host = players[0].Page;
        var code = await CreateRoomAsync(host);
        foreach (var (page, _) in players.Skip(1))
            await JoinByCodeAsync(page, code);
        foreach (var (page, _) in players)
            await ReadyAsync(page);
        await Expect(host.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        await host.Locator("[data-testid='start-btn']").ClickAsync();
        await host.WaitForURLAsync(new Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        var gameId = Guid.Parse(Regex.Match(host.Url, "/games/([0-9a-fA-F-]{36})").Groups[1].Value);
        await WaitForStatusAsync(gameId, GameStatus.Active);
        return (players, gameId);
    }

    public async Task<IBrowserContext> NewContextAsync(string language, int width, int height)
    {
        var context = await _app.Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = height } });
        _contexts.Add(context);
        var switched = await context.APIRequest.GetAsync(BaseUrl + "/language/" + language + "?returnUrl=%2F");
        Assert.True(switched.Ok, "The language switch failed.");
        return context;
    }

    public async Task<(IPage Page, string Email)> NewPlayerAsync(string displayName, string language, int width, int height)
    {
        var context = await NewContextAsync(language, width, height);
        var email = $"responsive-{Guid.NewGuid():N}@example.test";
        var home = await context.APIRequest.GetAsync(BaseUrl + "/");
        var headers = new Dictionary<string, string>();
        var token = Regex.Match(await home.TextAsync(), "<meta name=\"csrf-token\" content=\"([^\"]+)\"");
        if (token.Success)
            headers["X-CSRF-TOKEN"] = System.Net.WebUtility.HtmlDecode(token.Groups[1].Value);

        var registered = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/register",
            new() { DataObject = new { email, password = BrowserApplication.Password, displayName }, Headers = headers });
        Assert.True(registered.Ok, $"Register failed ({registered.Status}): {await registered.TextAsync()}");
        var login = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/login",
            new() { DataObject = new { email, password = BrowserApplication.Password }, Headers = headers });
        Assert.True(login.Ok, $"Login failed ({login.Status}): {await login.TextAsync()}");

        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/");
        await Expect(page.Locator("[data-testid='create-submit']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        return (page, email);
    }

    public async Task<string> CreateRoomAsync(IPage host)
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

    public async Task JoinByCodeAsync(IPage page, string code)
    {
        await page.GotoAsync(BaseUrl + "/");
        await page.Locator("[data-testid='join-code']").FillAsync(code);
        await page.Locator("[data-testid='join-submit']").ClickAsync();
        await page.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        await Expect(page.Locator("[data-testid='lobby']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
    }

    public static async Task ReadyAsync(IPage page)
    {
        await Expect(page.Locator("[data-testid='ready-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        await page.Locator("[data-testid='ready-btn']").ClickAsync();
        await Expect(page.Locator("[data-testid='ready-btn']")).ToHaveAttributeAsync("aria-pressed", "true",
            new() { Timeout = ExpectTimeoutMs });
    }

    // Open the fresh tab first and close the old one once it is live, so the player never
    // loses their last game connection (each player has one reconnect grace per game).
    public async Task<IPage> RefreshAsync(IPage page, Guid gameId)
    {
        var fresh = await page.Context.NewPageAsync();
        await fresh.GotoAsync(BaseUrl + "/games/" + gameId);
        await Expect(fresh.Locator("[data-testid='game-hub-state']")).ToHaveAttributeAsync("data-state", "live",
            new() { Timeout = ExpectTimeoutMs });
        await page.CloseAsync();
        return fresh;
    }

    public async Task<string?> RoleAsync(IPage page, Guid gameId)
    {
        var response = await page.APIRequest.GetAsync(BaseUrl + "/api/v1/games/" + gameId + "/state");
        using var document = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
        return document.RootElement.TryGetProperty("myPrivateView", out var view)
            && view.ValueKind == System.Text.Json.JsonValueKind.Object
            ? view.GetProperty("role").GetString()
            : null;
    }

    public async Task SetPhaseAsync(Guid gameId, Phase phase)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        // Write directly: the running app may update the game at the same time.
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games
            .Where(game => game.Id == gameId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(game => game.Round, (byte)1)
                .SetProperty(game => game.Phase, phase)
                .SetProperty(game => game.PhaseEndsAt, DateTime.UtcNow.AddMinutes(5)));
    }

    public async Task ReleaseCluesAsync(Guid gameId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var game = await db.Games.SingleAsync(item => item.Id == gameId);
        await scope.ServiceProvider.GetRequiredService<IClueReleaseService>()
            .ReleaseCurrentRoundAsync(game, game.StateVersion, DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    public async Task<string> CriminalIdAsync(Guid gameId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().GamePlayers
            .Where(player => player.GameId == gameId && player.Role == GameRole.Criminal)
            .Select(player => player.UserId).SingleAsync();
    }

    public async Task WaitForStatusAsync(Guid gameId, GameStatus expected)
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
}
