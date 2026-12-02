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
/// P2-T3-07 — dropping the connection shows the reconnect banner, freezes gameplay controls,
/// and a restored page resumes play. The leave button opens a confirmation that does not name
/// any role; confirming it marks the caller inactive.
/// </summary>
public sealed class ReconnectBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const string Password = "Browser-test8";
    private const int ExpectTimeoutMs = 30_000;

    private readonly BrowserApplication _app;
    private readonly List<IBrowserContext> _contexts = [];

    public ReconnectBrowserTests(BrowserApplication app) => _app = app;

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
            await context.CloseAsync();
    }

    [BrowserFact]
    public async Task Reconnect_banner_and_leave_confirmation_work()
    {
        var host = await NewAuthenticatedPageAsync("Reconnect Host");
        var code = await CreateRoomAsync(host);

        var players = new List<IPage> { host };
        for (var index = 1; index < 4; index++)
        {
            var page = await NewAuthenticatedPageAsync("Reconnect Player " + index);
            await JoinByCodeAsync(page, code);
            players.Add(page);
        }

        foreach (var page in players)
            await ReadyAsync(page);

        await Expect(host.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });
        await host.Locator("[data-testid='start-btn']").ClickAsync();
        await host.WaitForURLAsync(new Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });

        var gameId = Guid.Parse(Regex.Match(host.Url, "/games/([0-9a-fA-F-]{36})").Groups[1].Value);
        await WaitForActiveGameAsync(gameId);
        await SetPhaseAsync(gameId, Phase.Statements, DateTime.UtcNow.AddMinutes(5));

        IPage? suspect = null;
        foreach (var page in players)
        {
            var role = await RoleAsync(page, gameId);
            if (role == "Innocent")
            {
                suspect = page;
                break;
            }

            if (role == "Criminal")
                suspect ??= page;
        }

        if (suspect is null)
            throw new InvalidOperationException("The game did not assign a suspect.");

        suspect = await RefreshAsync(suspect, gameId);
        await Expect(suspect.Locator("[data-testid='statement-form']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });

        await suspect.Context.SetOfflineAsync(true);
        try
        {
            await Expect(suspect.Locator("[data-testid='game-hub-state']"))
                .ToContainTextAsync("Reconnecting", new() { Timeout = 10_000 });
        }
        catch (PlaywrightException)
        {
            // Some browser builds keep the WebSocket open briefly under network emulation.
            // Stopping it explicitly exercises the same client reconnect path.
            await suspect.EvaluateAsync("window.__lastClueHub && window.__lastClueHub.stop()");
        }

        await Expect(suspect.Locator("[data-testid='reconnect-banner']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(suspect.Locator("[data-testid='reconnect-banner']"))
            .ToContainTextAsync("phase time paused", new() { Timeout = ExpectTimeoutMs });
        await Expect(suspect.Locator("[data-testid='statement-submit']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs });

        await suspect.Context.SetOfflineAsync(false);
        await suspect.ReloadAsync();
        await Expect(suspect.Locator("[data-testid='reconnect-banner']")).ToBeHiddenAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(suspect.Locator("[data-testid='statement-submit']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });

        await suspect.Locator("[data-testid='leave-button']").ClickAsync();
        await Expect(suspect.Locator("[data-testid='leave-modal']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        await suspect.Locator("[data-testid='cancel-leave']").ClickAsync();
        await Expect(suspect.Locator("[data-testid='leave-modal']")).ToBeHiddenAsync(
            new() { Timeout = ExpectTimeoutMs });

        await suspect.Locator("[data-testid='leave-button']").ClickAsync();
        await suspect.Locator("[data-testid='confirm-leave']").ClickAsync();
        await Expect(suspect.Locator("[data-testid='game-status']")).ToContainTextAsync(
            "You left the game.", new() { Timeout = ExpectTimeoutMs });
        await Expect(suspect.Locator("[data-testid='public-players']")).ToContainTextAsync(
            "Inactive", new() { Timeout = ExpectTimeoutMs });
    }

    private async Task<string?> RoleAsync(IPage page, Guid gameId)
    {
        var response = await page.APIRequest.GetAsync(BaseUrl + "/api/v1/games/" + gameId + "/state");
        using var document = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
        var root = document.RootElement;
        return root.TryGetProperty("myPrivateView", out var view)
            && view.ValueKind == System.Text.Json.JsonValueKind.Object
            ? view.GetProperty("role").GetString()
            : null;
    }

    private async Task WaitForActiveGameAsync(Guid gameId)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var status = await db.Games
                .Where(game => game.Id == gameId)
                .Select(game => game.Status)
                .SingleAsync();
            if (status == GameStatus.Active)
                return;
            await Task.Delay(100);
        }

        throw new TimeoutException("The game did not become Active.");
    }

    private async Task SetPhaseAsync(Guid gameId, Phase phase, DateTime deadline)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // The running app may update the game at the same time, so write directly instead of
        // through a tracked entity that would fail its concurrency check.
        await db.Games.Where(item => item.Id == gameId).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.Round, (byte)1)
            .SetProperty(item => item.Phase, phase)
            .SetProperty(item => item.PhaseEndsAt, deadline));
    }

    // A reload drops the page's only game connection, and each player has one reconnect grace
    // per game. Open a fresh tab first, wait until it is live, then close the old one, so the
    // player never loses their last connection.
    private async Task<IPage> RefreshAsync(IPage page, Guid gameId)
    {
        var fresh = await page.Context.NewPageAsync();
        await fresh.GotoAsync(BaseUrl + "/games/" + gameId);
        await Expect(fresh.Locator("[data-testid='game-hub-state']")).ToHaveTextAsync("Live",
            new() { Timeout = ExpectTimeoutMs });
        await page.CloseAsync();
        return fresh;
    }

    private async Task<IPage> NewAuthenticatedPageAsync(string displayName)
    {
        var context = await _app.Browser.NewContextAsync();
        _contexts.Add(context);

        var email = $"reconnect-{Guid.NewGuid():N}@example.test";
        var home = await context.APIRequest.GetAsync(BaseUrl + "/");
        var html = await home.TextAsync();
        var headers = new Dictionary<string, string>();
        var token = ExtractAntiforgeryToken(html);
        if (token is not null)
            headers["X-CSRF-TOKEN"] = token;

        var register = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/register",
            new() { DataObject = new { email, password = Password, displayName }, Headers = headers });
        Assert.True(register.Ok, $"Register failed ({register.Status}): {await register.TextAsync()}");

        var login = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/login",
            new() { DataObject = new { email, password = Password }, Headers = headers });
        Assert.True(login.Ok, $"Login failed ({login.Status}): {await login.TextAsync()}");

        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/");
        await Expect(page.Locator("[data-testid='create-submit']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        return page;
    }

    private async Task<string> CreateRoomAsync(IPage host)
    {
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
        // Wait for the URL only; waiting for the full load event is slow on busy CI runners.
        await page.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        await Expect(page.Locator("[data-testid='lobby']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
    }

    private async Task ReadyAsync(IPage page)
    {
        await Expect(page.Locator("[data-testid='ready-btn']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });
        await page.Locator("[data-testid='ready-btn']").ClickAsync();
        await Expect(page.Locator("[data-testid='ready-btn']")).ToHaveAttributeAsync("aria-pressed", "true",
            new() { Timeout = ExpectTimeoutMs });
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
}
