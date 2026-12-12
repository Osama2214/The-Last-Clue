using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;
namespace LastClue.UI.Tests;

// ============================================================================
// P1-T4-08 — Lobby UI end-to-end (Playwright, real browser):
//   * create room (English) -> lobby page, Start visible to host but disabled
//   * Home shows Resume while the membership is unfinished
//   * join by code from a second browser context
//   * ready toggles propagate; Start stays hidden for non-hosts
//   * Start enabled exactly when 4-8 members are ready AND connected
//   * one member cancels ready -> Start disables again (cross-client)
//   * Start click -> "Preparing the case" loading state, repeated starts disabled
//   * leave updates the other clients and returns the player home
//
// Adaptation points (see INTEGRATION.md "Playwright" section):
//   1. This class expects the existing BrowserApplication fixture with two members:
//      `string BaseUrl` and `IBrowser Browser`. If yours exposes a different
//      surface (e.g. a NewPageAsync helper), adapt NewContextAsync/BaseUrl below —
//      those are the only two fixture touch points.
//   2. If your browser tests share a collection (e.g. to serialize Playwright),
//      move this class onto that collection instead of IClassFixture.
//   3. Gating: if your project uses a skip attribute for database-dependent UI
//      tests (like SqlServerFact in Web.IntegrationTests), apply it to both facts.
// ============================================================================
public sealed class LobbyBrowserTests : IClassFixture<BrowserApplication>, IAsyncLifetime
{
    private const string Password = "Passw0rd!2026";
    private const int ExpectTimeoutMs = 20_000;

    private static readonly string[] AntiforgeryMetaNames =
        ["csrf-token", "RequestVerificationToken", "_csrf", "antiforgery-token"];

    private readonly BrowserApplication _app;
    private readonly List<IBrowserContext> _contexts = [];

    public LobbyBrowserTests(BrowserApplication app) => _app = app;

    private string BaseUrl => _app.BaseUrl.TrimEnd('/');

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
        {
            await context.CloseAsync();
        }
    }

    [BrowserFact]
    public async Task Lobby_create_join_ready_and_start_gating_work_end_to_end()
    {
        // ---- 1) Host creates a room and lands on the lobby ------------------
        var hostPage = await NewAuthenticatedPageAsync("Lobby Host");
        await hostPage.Locator("[data-testid='create-language']").SelectOptionAsync("en");
        await hostPage.Locator("[data-testid='create-submit']").ClickAsync();
        await hostPage.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs });

        // Start is visible to the host but disabled (1 member, not ready).
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs });

        // ---- 2) Home shows Resume while the membership is unfinished --------
        await hostPage.GotoAsync(BaseUrl + "/");
        await Expect(hostPage.Locator("[data-testid='resume-btn']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        await hostPage.Locator("[data-testid='resume-btn']").ClickAsync();
        await hostPage.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs });

        // ---- 3) A second player joins by code -------------------------------
        await Expect(hostPage.Locator("[data-testid='room-code']")).ToHaveTextAsync(
            new Regex("^[A-Z0-9]{4,12}$"), new() { Timeout = ExpectTimeoutMs });
        var code = (await hostPage.Locator("[data-testid='room-code']").TextContentAsync())!.Trim();

        var secondPage = await NewAuthenticatedPageAsync("Lobby Player 2");
        await JoinByCodeAsync(secondPage, code);

        await Expect(hostPage.Locator("[data-testid='member']")).ToHaveCountAsync(2,
            new() { Timeout = ExpectTimeoutMs });
        // The join reached the host as a live event, which carries no room code; it must stay shown.
        Assert.Equal(code, (await hostPage.Locator("[data-testid='room-code']").TextContentAsync())?.Trim());
        await Expect(secondPage.Locator("[data-testid='member']")).ToHaveCountAsync(2,
            new() { Timeout = ExpectTimeoutMs });

        // Start stays hidden for non-hosts and disabled for the host (below 4 members).
        await Expect(secondPage.Locator("[data-testid='start-btn']")).ToBeHiddenAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs });

        // ---- 4) Everyone toggles Ready ---------------------------------------
        await ToggleReadyAsync(hostPage);
        await ToggleReadyAsync(secondPage);
        await Expect(hostPage.Locator("[data-testid='member'][data-ready='true']")).ToHaveCountAsync(2,
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs }); // still only 2 of the required 4 members

        // ---- 5) Players 3 and 4 join and get ready --------------------------
        var thirdPage = await NewAuthenticatedPageAsync("Lobby Player 3");
        var fourthPage = await NewAuthenticatedPageAsync("Lobby Player 4");
        await JoinByCodeAsync(thirdPage, code);
        await JoinByCodeAsync(fourthPage, code);

        await Expect(hostPage.Locator("[data-testid='member']")).ToHaveCountAsync(4,
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='member'][data-connected='true']")).ToHaveCountAsync(4,
            new() { Timeout = ExpectTimeoutMs });

        // Joining clears everyone's readiness, so the first two players ready up again.
        await Expect(hostPage.Locator("[data-testid='member'][data-ready='true']")).ToHaveCountAsync(0,
            new() { Timeout = ExpectTimeoutMs });
        await ToggleReadyAsync(hostPage);
        await ToggleReadyAsync(secondPage);
        await ToggleReadyAsync(thirdPage);
        await ToggleReadyAsync(fourthPage);
        await Expect(hostPage.Locator("[data-testid='member'][data-ready='true']")).ToHaveCountAsync(4,
            new() { Timeout = ExpectTimeoutMs });

        // All 4 members ready and connected: Start enables for the host only.
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(secondPage.Locator("[data-testid='start-btn']")).ToBeHiddenAsync(
            new() { Timeout = ExpectTimeoutMs });

        // ---- 6) One member cancels Ready -> Start disables again -------------
        await ToggleReadyAsync(secondPage);
        await Expect(hostPage.Locator("[data-testid='member'][data-ready='true']")).ToHaveCountAsync(3,
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs });

        // ---- 7) Ready again -> Start -> loading state, repeated starts off ---
        await ToggleReadyAsync(secondPage);
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });

        await hostPage.Locator("[data-testid='start-btn']").ClickAsync();
        await Expect(hostPage.Locator("[data-testid='start-status']")).ToContainTextAsync(
            "Preparing the case", new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='start-btn']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='ready-btn']")).ToBeDisabledAsync(
            new() { Timeout = ExpectTimeoutMs });
    }

    [BrowserFact]
    public async Task Lobby_leave_updates_other_clients_and_returns_the_player_home()
    {
        var hostPage = await NewAuthenticatedPageAsync("Leave Host");
        await hostPage.Locator("[data-testid='create-submit']").ClickAsync();
        await hostPage.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs });
        await Expect(hostPage.Locator("[data-testid='room-code']")).ToHaveTextAsync(
            new Regex("^[A-Z0-9]{4,12}$"), new() { Timeout = ExpectTimeoutMs });
        var code = (await hostPage.Locator("[data-testid='room-code']").TextContentAsync())!.Trim();

        var playerPage = await NewAuthenticatedPageAsync("Leave Player");
        await JoinByCodeAsync(playerPage, code);
        await Expect(hostPage.Locator("[data-testid='member']")).ToHaveCountAsync(2,
            new() { Timeout = ExpectTimeoutMs });

        await playerPage.Locator("[data-testid='leave-btn']").ClickAsync();
        await playerPage.WaitForURLAsync(new Regex("/$|/\\?"),
            new() { Timeout = ExpectTimeoutMs });   // back on Home

        await Expect(hostPage.Locator("[data-testid='member']")).ToHaveCountAsync(1,
            new() { Timeout = ExpectTimeoutMs });
    }

    [BrowserFact]
    public async Task A_waiting_room_can_be_left_from_the_home_page()
    {
        var page = await NewAuthenticatedPageAsync("Home Leaver");
        await page.Locator("[data-testid='create-submit']").ClickAsync();
        await page.WaitForURLAsync(new Regex("/rooms/.+/lobby"), new() { Timeout = ExpectTimeoutMs });

        await page.GotoAsync(BaseUrl + "/");
        await Expect(page.Locator("[data-testid='resume-btn']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        await page.Locator("[data-testid='home-leave-btn']").ClickAsync();
        await Expect(page.Locator("[data-testid='home-leave-dialog']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });

        // "Stay" closes the question and keeps the membership.
        await page.Locator("[data-testid='home-leave-cancel']").ClickAsync();
        await Expect(page.Locator("[data-testid='home-leave-dialog']")).ToBeHiddenAsync();
        await Expect(page.Locator("[data-testid='resume-card']")).ToBeVisibleAsync();

        await page.Locator("[data-testid='home-leave-btn']").ClickAsync();
        await page.Locator("[data-testid='home-leave-confirm']").ClickAsync();

        // Back to the create / join cards: the membership is gone.
        await Expect(page.Locator("[data-testid='create-card']")).ToBeVisibleAsync(new() { Timeout = ExpectTimeoutMs });
        await Expect(page.Locator("[data-testid='resume-card']")).ToHaveCountAsync(0);
    }

    // ========================================================================
    // Helpers
    // ========================================================================

    private async Task<IPage> NewAuthenticatedPageAsync(string displayName)
    {
        var context = await _app.Browser.NewContextAsync();
        _contexts.Add(context);

        // Register + sign in through the API using the browser context's cookie
        // jar (same cookies the pages will use). This mirrors what the register
        // and login pages do through auth.js, without depending on their markup.
        var email = $"lobby-{Guid.NewGuid():N}@example.test";
        var home = await context.APIRequest.GetAsync(BaseUrl + "/");
        var html = await home.TextAsync();
        var headers = new Dictionary<string, string>();
        var token = ExtractAntiforgeryToken(html);
        if (token is not null)
        {
            headers["X-CSRF-TOKEN"] = token;
        }

        var register = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/register",
            new() { DataObject = new { email, password = Password, displayName }, Headers = headers });
        Assert.True(register.Ok,
            $"Register failed ({register.Status}): {await register.TextAsync()}");

        var login = await context.APIRequest.PostAsync(BaseUrl + "/api/v1/auth/login",
            new() { DataObject = new { email, password = Password }, Headers = headers });
        Assert.True(login.Ok,
            $"Login failed ({login.Status}): {await login.TextAsync()}");

        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/");
        await Expect(page.Locator("[data-testid='create-submit']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
        return page;
    }

    private async Task JoinByCodeAsync(IPage page, string code)
    {
        await page.GotoAsync(BaseUrl + "/");
        await page.Locator("[data-testid='join-code']").FillAsync(code);
        await page.Locator("[data-testid='join-submit']").ClickAsync();
        // Wait for the URL only: the lobby's own assertions cover the page being ready, and
        // waiting for the full load event is slow on busy CI runners.
        await page.WaitForURLAsync(new Regex("/rooms/.+/lobby"),
            new() { Timeout = ExpectTimeoutMs, WaitUntil = WaitUntilState.Commit });
        await Expect(page.Locator("[data-testid='lobby']")).ToBeVisibleAsync(
            new() { Timeout = ExpectTimeoutMs });
    }

    private static async Task ToggleReadyAsync(IPage page)
    {
        await Expect(page.Locator("[data-testid='ready-btn']")).ToBeEnabledAsync(
            new() { Timeout = ExpectTimeoutMs });
        await page.Locator("[data-testid='ready-btn']").ClickAsync();
    }

    /// <summary>Finds the antiforgery token in the layout's meta tag, regardless
    /// of which conventional name the project uses.</summary>
    private static string? ExtractAntiforgeryToken(string html)
    {
        foreach (Match tag in Regex.Matches(html, "<meta\\b[^>]*>", RegexOptions.IgnoreCase))
        {
            string? name = null;
            string? content = null;
            foreach (Match attribute in Regex.Matches(tag.Value, "([a-zA-Z-]+)\\s*=\\s*[\"']([^\"']*)[\"']"))
            {
                if (attribute.Groups[1].Value.Equals("name", StringComparison.OrdinalIgnoreCase))
                {
                    name = attribute.Groups[2].Value;
                }
                if (attribute.Groups[1].Value.Equals("content", StringComparison.OrdinalIgnoreCase))
                {
                    content = attribute.Groups[2].Value;
                }
            }
            if (name is not null && AntiforgeryMetaNames.Contains(name)
                && !string.IsNullOrEmpty(content))
            {
                return System.Net.WebUtility.HtmlDecode(content);
            }
        }
        return null;
    }
}
