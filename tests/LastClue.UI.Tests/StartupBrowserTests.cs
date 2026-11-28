using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LastClue.UI.Tests;

/// <summary>
/// P1-T5-16 — the startup path from the lobby to the game screen with the fallback library
/// and a disabled AI provider. The browser fixture seeds the library and settings.
/// </summary>
public sealed class StartupBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const string Password = "Browser-test8";
    private const int ExpectTimeoutMs = 30_000;

    private readonly BrowserApplication _app;
    private readonly List<IBrowserContext> _contexts = [];

    public StartupBrowserTests(BrowserApplication app) => _app = app;

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
            await context.CloseAsync();
    }

    [BrowserFact]
    public async Task Start_lands_on_the_game_screen_with_a_fallback_case()
    {
        var host = await NewAuthenticatedPageAsync("Startup Host");
        var code = await CreateRoomAsync(host);

        var players = new List<IPage> { host };
        for (var index = 1; index < 4; index++)
        {
            var page = await NewAuthenticatedPageAsync("Startup Player " + index);
            await JoinByCodeAsync(page, code);
            players.Add(page);
        }

        foreach (var page in players)
            await ReadyAsync(page);

        await Expect(host.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });
        await host.Locator("[data-testid='start-btn']").ClickAsync();

        await host.WaitForURLAsync(new Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(host.Locator("[data-testid='game']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(host.Locator("[data-testid='game-briefing']")).Not.ToHaveTextAsync("Loading…",
            new() { Timeout = ExpectTimeoutMs });
        await Expect(host.Locator("[data-testid='private-panel']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
    }

    private async Task<IPage> NewAuthenticatedPageAsync(string displayName)
    {
        var context = await _app.Browser.NewContextAsync();
        _contexts.Add(context);

        var email = $"startup-{Guid.NewGuid():N}@example.test";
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
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(host.Locator("[data-testid='room-code']")).ToHaveTextAsync(
            new Regex("^[A-Z0-9]{4,12}$"), new() { Timeout = ExpectTimeoutMs });
        return (await host.Locator("[data-testid='room-code']").TextContentAsync())!.Trim();
    }

    private async Task JoinByCodeAsync(IPage page, string code)
    {
        await page.GotoAsync(BaseUrl + "/");
        await page.Locator("[data-testid='join-code']").FillAsync(code);
        await Expect(page.Locator("[data-testid='join-submit']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        // Check the join response itself so a failure reports the API error instead of a navigation timeout.
        var join = await page.RunAndWaitForResponseAsync(
            () => page.Locator("[data-testid='join-submit']").ClickAsync(),
            response => response.Url.Contains("/api/v1/rooms/join") && response.Request.Method == "POST",
            new() { Timeout = ExpectTimeoutMs });
        if (!join.Ok)
            Assert.Fail($"Join failed ({join.Status}): {await join.TextAsync()}");
        // Wait for DOMContentLoaded, not the full load event, which is slow on CI runners.
        await page.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(page.Locator("[data-testid='lobby']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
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
                return System.Net.WebUtility.HtmlDecode(content);
        }

        return null;
    }
}
