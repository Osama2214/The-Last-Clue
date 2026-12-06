using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using LastClue.Application.Domain;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LastClue.UI.Tests;

/// <summary>
/// P2-T5-04 — keyboard-only sign-in, lobby, questioning and accusation with a visible focus
/// indicator, and an axe scan (WCAG 2.1 A and AA, contrast included) of the core pages.
/// </summary>
public sealed class AccessibilityBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const int ExpectTimeoutMs = BrowserGameDriver.ExpectTimeoutMs;
    private static readonly string[] Names = ["Keyboard Host", "Keyboard Two", "Keyboard Three", "Keyboard Four"];

    private readonly BrowserApplication _app;
    private readonly BrowserGameDriver _driver;

    public AccessibilityBrowserTests(BrowserApplication app)
    {
        _app = app;
        _driver = new BrowserGameDriver(app);
    }

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _driver.DisposeAsync();

    [SqlBrowserFact]
    public async Task Sign_in_lobby_questioning_and_accusation_work_with_the_keyboard_only()
    {
        // Sign in: an existing account, typed and submitted without the mouse.
        var (_, email) = await _driver.NewPlayerAsync("Keyboard Account", "en", 1280, 800);
        var context = await _driver.NewContextAsync("en", 1280, 800);
        var login = await context.NewPageAsync();
        await login.GotoAsync(BaseUrl + "/Account/Login");
        await TabToAsync(login, "#email");
        await login.Keyboard.TypeAsync(email);
        await TabToAsync(login, "#password");
        await login.Keyboard.TypeAsync(BrowserApplication.Password);
        await login.Keyboard.PressAsync("Enter");
        await Expect(login.Locator("[data-testid='nav-profile']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });

        // Lobby: every player marks ready with the keyboard.
        var players = new List<(IPage Page, string Email)>();
        foreach (var name in Names)
            players.Add(await _driver.NewPlayerAsync(name, "en", 1280, 800));
        var code = await _driver.CreateRoomAsync(players[0].Page);
        foreach (var (page, _) in players.Skip(1))
            await _driver.JoinByCodeAsync(page, code);
        foreach (var (page, _) in players)
        {
            await Expect(page.Locator("[data-testid='ready-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
            await TabToAsync(page, "[data-testid='ready-btn']");
            await page.Keyboard.PressAsync("Space");
            await Expect(page.Locator("[data-testid='ready-btn']")).ToHaveAttributeAsync("aria-pressed", "true",
                new() { Timeout = ExpectTimeoutMs });
        }

        var host = players[0].Page;
        await Expect(host.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(new() { Timeout = ExpectTimeoutMs });
        await TabToAsync(host, "[data-testid='start-btn']");
        await host.Keyboard.PressAsync("Enter");
        await host.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        var gameId = Guid.Parse(System.Text.RegularExpressions.Regex.Match(host.Url, "/games/([0-9a-fA-F-]{36})").Groups[1].Value);
        await _driver.WaitForStatusAsync(gameId, GameStatus.Active);

        var detectiveIndex = 0;
        for (var index = 0; index < players.Count; index++)
            if (await _driver.RoleAsync(players[index].Page, gameId) == "Detective")
                detectiveIndex = index;

        // Questioning: choose a suspect with the arrow keys, type the question and submit.
        await _driver.SetPhaseAsync(gameId, Phase.Questioning);
        var detective = await _driver.RefreshAsync(players[detectiveIndex].Page, gameId);
        await Expect(detective.Locator("[data-testid='game-announcer']")).ToHaveTextAsync("Round 1: Questioning",
            new() { Timeout = ExpectTimeoutMs });
        // The suspect picker is the site's own list: its button takes the focus, the arrow opens
        // the list and Enter picks the highlighted suspect.
        await TabToAsync(detective, "#question-target-button");
        await detective.Keyboard.PressAsync("ArrowDown");
        await detective.Keyboard.PressAsync("Enter");
        Assert.NotEqual("", await detective.Locator("[data-testid='question-target']").InputValueAsync());
        await TabToAsync(detective, "[data-testid='question-text']");
        await detective.Keyboard.TypeAsync("Where were you at nine?");
        await TabToAsync(detective, "[data-testid='question-submit']");
        await detective.Keyboard.PressAsync("Enter");
        await Expect(detective.Locator("[data-testid='game-status']")).ToHaveTextAsync("Question asked.",
            new() { Timeout = ExpectTimeoutMs });

        // Accusation: move through the suspects until the criminal is selected, then confirm.
        await _driver.SetPhaseAsync(gameId, Phase.Accusation);
        detective = await _driver.RefreshAsync(detective, gameId);
        var criminalId = await _driver.CriminalIdAsync(gameId);
        await TabToAsync(detective, "#vote-target-button");
        for (var step = 0; step < 8 && await detective.Locator("[data-testid='vote-target']").InputValueAsync() != criminalId; step++)
        {
            // Open the list (it highlights the current choice), move one down once a choice exists, pick.
            var chosen = await detective.Locator("[data-testid='vote-target']").InputValueAsync() != "";
            await detective.Keyboard.PressAsync("ArrowDown");
            if (chosen)
                await detective.Keyboard.PressAsync("ArrowDown");
            await detective.Keyboard.PressAsync("Enter");
        }
        Assert.Equal(criminalId, await detective.Locator("[data-testid='vote-target']").InputValueAsync());
        await TabToAsync(detective, "[data-testid='vote-submit']");
        await detective.Keyboard.PressAsync("Enter");
        await _driver.WaitForStatusAsync(gameId, GameStatus.Completed);
    }

    [SqlBrowserTheory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task Core_pages_have_no_wcag_a_or_aa_violations(string language)
    {
        var violations = new List<string>();
        var anonymous = await _driver.NewContextAsync(language, 1280, 800);
        var page = await anonymous.NewPageAsync();
        foreach (var path in new[] { "/", "/Account/Login", "/Account/Register" })
        {
            await page.GotoAsync(BaseUrl + path);
            violations.AddRange(await ScanAsync(page, path));
        }

        var players = new List<(IPage Page, string Email)>();
        foreach (var name in Names)
            players.Add(await _driver.NewPlayerAsync(name, language, 1280, 800));
        var host = players[0].Page;
        violations.AddRange(await ScanAsync(host, "home"));
        var code = await _driver.CreateRoomAsync(host);
        foreach (var (player, _) in players.Skip(1))
            await _driver.JoinByCodeAsync(player, code);
        await Expect(host.Locator("[data-testid='member-list'] > li")).ToHaveCountAsync(4, new() { Timeout = ExpectTimeoutMs });
        violations.AddRange(await ScanAsync(host, "lobby"));

        foreach (var (player, _) in players)
            await BrowserGameDriver.ReadyAsync(player);
        await host.Locator("[data-testid='start-btn']").ClickAsync();
        await host.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/games/[0-9a-fA-F-]{36}"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        var gameId = Guid.Parse(System.Text.RegularExpressions.Regex.Match(host.Url, "/games/([0-9a-fA-F-]{36})").Groups[1].Value);
        await _driver.WaitForStatusAsync(gameId, GameStatus.Active);

        var roles = new Dictionary<string, int>();
        for (var index = 0; index < players.Count; index++)
            roles[await _driver.RoleAsync(players[index].Page, gameId) ?? "?"] = index;
        var watched = new[] { roles["Detective"], roles.TryGetValue("Innocent", out var innocent) ? innocent : roles["Criminal"] };

        foreach (var phase in new[] { Phase.Statements, Phase.Questioning, Phase.ClueRelease, Phase.Accusation })
        {
            await _driver.SetPhaseAsync(gameId, phase);
            if (phase == Phase.ClueRelease)
                await _driver.ReleaseCluesAsync(gameId);
            foreach (var index in watched)
            {
                var fresh = await _driver.RefreshAsync(players[index].Page, gameId);
                players[index] = (fresh, players[index].Email);
                violations.AddRange(await ScanAsync(fresh, $"game {phase}"));
            }
        }

        var detective = players[roles["Detective"]].Page;
        await detective.Locator("[data-testid='vote-target']").SelectOptionAsync(await _driver.CriminalIdAsync(gameId));
        await detective.Locator("[data-testid='vote-submit']").ClickAsync();
        await _driver.WaitForStatusAsync(gameId, GameStatus.Completed);

        var after = await detective.Context.NewPageAsync();
        foreach (var path in new[] { "/games/" + gameId + "/result", "/profile" })
        {
            await after.GotoAsync(BaseUrl + path);
            violations.AddRange(await ScanAsync(after, path));
        }

        Assert.True(violations.Count == 0, "Accessibility violations:\n" + string.Join("\n", violations.Distinct()));
    }

    private static async Task<IEnumerable<string>> ScanAsync(IPage page, string step)
    {
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        var result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"] }
        });
        Assert.NotEmpty(result.Passes); // axe really ran on the page
        return result.Violations.SelectMany(violation => violation.Nodes.Select(node =>
            $"{step}: {violation.Id} ({violation.Help}) at {node.Target}"));
    }

    // Presses Tab until the element is focused and checks that the focus is visible.
    private static async Task TabToAsync(IPage page, string selector)
    {
        for (var press = 0; press < 150; press++)
        {
            if (await page.EvaluateAsync<bool>("selector => document.activeElement?.matches(selector) ?? false", selector))
            {
                var visible = await page.EvaluateAsync<bool>("""
                    () => {
                        const style = getComputedStyle(document.activeElement);
                        return (style.outlineStyle !== "none" && parseFloat(style.outlineWidth) > 0) || style.boxShadow !== "none";
                    }
                    """);
                Assert.True(visible, $"{selector} has no visible focus indicator.");
                return;
            }

            await page.Keyboard.PressAsync("Tab");
        }

        throw new InvalidOperationException($"Tab never reached {selector}.");
    }
}
