using System.Text.RegularExpressions;
using LastClue.Application.Domain;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LastClue.UI.Tests;

/// <summary>
/// P2-T5-03 — the core pages fit a 360 px phone and a desktop window in English and Arabic,
/// with 40-character player names and long error messages, without horizontal page scrolling.
/// </summary>
public sealed class ResponsiveBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const int ExpectTimeoutMs = BrowserGameDriver.ExpectTimeoutMs;

    // A name with spaces and a name with none: both must wrap instead of widening the page.
    private static readonly string[] LongNames =
    [
        "Investigator Alexandra Montgomery-Smythe",
        "Unbreakablenamewithoutanyspacesatall0001",
        "محققة الشرطة الرئيسية في القضية رقم واحد",
        "Detective Constantinos Papadopoulos Jr."
    ];

    private readonly BrowserApplication _app;
    private readonly BrowserGameDriver _driver;

    public ResponsiveBrowserTests(BrowserApplication app)
    {
        _app = app;
        _driver = new BrowserGameDriver(app);
    }

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _driver.DisposeAsync();

    [SqlBrowserTheory]
    [InlineData("en", 360, 780)]
    [InlineData("ar", 360, 780)]
    [InlineData("ar", 1280, 800)]
    public async Task Core_pages_fit_the_window_with_long_names_in_both_languages(string language, int width, int height)
    {
        var anonymous = await _driver.NewContextAsync(language, width, height);
        var login = await anonymous.NewPageAsync();
        await login.GotoAsync(BaseUrl + "/Account/Login");
        await AssertFitsAsync(login, "login");
        await login.Locator("#email").FillAsync("nobody-with-a-very-long-address-for-wrapping@example.test");
        await login.Locator("#password").FillAsync("Incorrect8");
        await login.Locator("button[type='submit']").ClickAsync();
        await Expect(login.Locator("[data-form-error]")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        await AssertFitsAsync(login, "login error");

        var register = await anonymous.NewPageAsync();
        await register.GotoAsync(BaseUrl + "/Account/Register");
        await AssertFitsAsync(register, "register");

        var players = new List<(IPage Page, string Email)>();
        foreach (var name in LongNames)
            players.Add(await _driver.NewPlayerAsync(name, language, width, height));
        var host = players[0].Page;
        await AssertFitsAsync(host, "home");

        // A long server error on the home page.
        await host.Locator("[data-testid='join-code']").FillAsync("ZZZZZZZZZZZZ");
        await host.Locator("[data-testid='join-submit']").ClickAsync();
        await Expect(host.Locator("[data-testid='home-error']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        await AssertFitsAsync(host, "home error");

        var code = await _driver.CreateRoomAsync(host);
        foreach (var (page, _) in players.Skip(1))
            await _driver.JoinByCodeAsync(page, code);
        await Expect(host.Locator("[data-testid='member-list'] > li")).ToHaveCountAsync(4, new() { Timeout = ExpectTimeoutMs });
        await AssertFitsAsync(host, "lobby");

        foreach (var (page, _) in players)
            await BrowserGameDriver.ReadyAsync(page);
        await Expect(host.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        await host.Locator("[data-testid='start-btn']").ClickAsync();
        await host.WaitForURLAsync(new Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        var gameId = Guid.Parse(Regex.Match(host.Url, "/games/([0-9a-fA-F-]{36})").Groups[1].Value);
        await _driver.WaitForStatusAsync(gameId, GameStatus.Active);

        var roles = new Dictionary<string, int>();
        for (var index = 0; index < players.Count; index++)
            roles[await _driver.RoleAsync(players[index].Page, gameId) ?? "?"] = index;
        var detectiveIndex = roles["Detective"];
        var suspectIndex = roles.TryGetValue("Innocent", out var innocent) ? innocent : roles["Criminal"];

        foreach (var phase in new[] { Phase.Briefing, Phase.Statements, Phase.Questioning, Phase.ClueRelease, Phase.Accusation })
        {
            await _driver.SetPhaseAsync(gameId, phase);
            if (phase == Phase.ClueRelease)
                await _driver.ReleaseCluesAsync(gameId);
            // Every player, because the roles (and so the long names in each form) are assigned at random.
            for (var index = 0; index < players.Count; index++)
            {
                var page = await _driver.RefreshAsync(players[index].Page, gameId);
                players[index] = (page, players[index].Email);
                await AssertFitsAsync(page, $"game {phase} as player {index + 1}{(index == detectiveIndex ? " (detective)" : "")}");
            }

            if (phase == Phase.Statements)
            {
                var suspect = players[suspectIndex].Page;
                await suspect.Locator("[data-testid='statement-text']").FillAsync(string.Join(' ', Enumerable.Repeat("Overlongwordwithoutbreaks", 12)));
                await suspect.Locator("[data-testid='statement-submit']").ClickAsync();
                await Expect(suspect.Locator("[data-testid='public-statements'] li")).ToHaveCountAsync(1, new() { Timeout = ExpectTimeoutMs });
                await AssertFitsAsync(suspect, "game statement");
            }
        }

        // The detective catches the criminal; the result page must fit as well.
        var detective = players[detectiveIndex].Page;
        await detective.Locator("[data-testid='vote-target']").SelectOptionAsync(await _driver.CriminalIdAsync(gameId));
        await detective.Locator("[data-testid='vote-submit']").ClickAsync();
        await _driver.WaitForStatusAsync(gameId, GameStatus.Completed);
        var result = await detective.Context.NewPageAsync();
        await result.GotoAsync(BaseUrl + "/games/" + gameId + "/result");
        await Expect(result.Locator("[data-testid='result-player']")).ToHaveCountAsync(4, new() { Timeout = ExpectTimeoutMs });
        await AssertFitsAsync(result, "result");

        foreach (var path in new[] { "/profile", "/leaderboard" })
        {
            await result.GotoAsync(BaseUrl + path);
            await AssertFitsAsync(result, path);
        }
    }

    private static async Task AssertFitsAsync(IPage page, string step)
    {
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        var sizes = await page.EvaluateAsync<int[]>("[document.documentElement.scrollWidth, innerWidth]");
        if (sizes[0] <= sizes[1])
            return;

        // Name the innermost elements that stick out, so a failure says what to fix.
        var culprits = await page.EvaluateAsync<string[]>("""
            () => [...document.body.querySelectorAll("*")]
                .filter(element => element.getBoundingClientRect().right > innerWidth + 1
                    && ![...element.children].some(child => child.getBoundingClientRect().right > innerWidth + 1))
                .slice(0, 5)
                .map(element => `${element.tagName.toLowerCase()}.${element.className} [${element.dataset.testid ?? ""}] right=${Math.round(element.getBoundingClientRect().right)}`)
            """);
        Assert.Fail($"The {step} page scrolls horizontally: {sizes[0]} px content in a {sizes[1]} px window. " +
            "Wide elements: " + string.Join("; ", culprits));
    }
}
