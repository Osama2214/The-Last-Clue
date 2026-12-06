using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LastClue.Web.IntegrationTests;

/// <summary>P2-T5-01 and P2-T5-02 — the language switch, the right-to-left layout and the Arabic text.</summary>
public sealed partial class LocalizationTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
    });

    [Fact]
    public async Task English_is_the_default_and_the_page_offers_arabic()
    {
        var html = await NewClient().GetStringAsync("/Account/Login");

        Assert.Contains("<html lang=\"en\" dir=\"ltr\"", html);
        Assert.Matches(@"bootstrap\.min\.(\w+\.)?css", html);
        Assert.DoesNotContain("bootstrap.rtl.min.", html);
        Assert.Contains("href=\"/language/ar?returnUrl=%2FAccount%2FLogin\"", html);
        Assert.Contains(">Sign in</h1>", html);
    }

    [Fact]
    public async Task Choosing_arabic_returns_to_the_page_and_renders_it_right_to_left()
    {
        var client = NewClient();

        using var response = await client.GetAsync("/language/ar?returnUrl=%2FAccount%2FLogin");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/Login", response.Headers.Location?.OriginalString);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith(".AspNetCore.Culture=", StringComparison.Ordinal) && cookie.Contains("uic%3Dar"));

        var html = await client.GetStringAsync("/Account/Login");
        Assert.Contains("<html lang=\"ar\" dir=\"rtl\"", html);
        Assert.Matches(@"bootstrap\.rtl\.min\.(\w+\.)?css", html);
        Assert.Contains(">سجّل دخول</h1>", html);
        Assert.Contains("href=\"/language/en?returnUrl=%2FAccount%2FLogin\"", html);
        Assert.Contains("id=\"site-text\"", html);

        await client.GetAsync("/language/en?returnUrl=%2F");
        Assert.Contains("<html lang=\"en\" dir=\"ltr\"", await client.GetStringAsync("/Account/Login"));
    }

    [Theory]
    [InlineData("https%3A%2F%2Fevil.example%2F")]
    [InlineData("%2F%2Fevil.example")]
    [InlineData("")]
    public async Task The_switch_only_returns_to_local_pages(string returnUrl)
    {
        using var response = await NewClient().GetAsync("/language/ar?returnUrl=" + returnUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task An_unsupported_language_is_not_stored()
    {
        using var response = await NewClient().GetAsync("/language/fr?returnUrl=%2F");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public void Every_text_key_in_the_player_pages_and_scripts_has_an_arabic_translation()
    {
        var web = WebProjectDirectory();
        var arabic = XDocument.Load(Path.Combine(web, "Resources", "SharedResource.ar.resx"))
            .Root!.Elements("data").ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!);

        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var view in Directory.EnumerateFiles(Path.Combine(web, "Views"), "*.cshtml", SearchOption.AllDirectories)
                     .Where(path => !path.Contains("AdminPages", StringComparison.Ordinal)))
            used.UnionWith(ViewKey().Matches(File.ReadAllText(view)).Select(match => match.Groups[1].Value));
        foreach (var script in Directory.EnumerateFiles(Path.Combine(web, "wwwroot", "js"), "*.js")
                     .Where(path => !path.EndsWith("admin.js", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(script);
            used.UnionWith(ScriptKey().Matches(text).Select(match => match.Groups[1].Value));
            used.UnionWith(ScriptFallback().Matches(text).Select(match => match.Groups[1].Value));
        }
        var client = Path.Combine(web, "..", "LastClue.Client", "src");
        foreach (var source in Directory.EnumerateFiles(client, "*.ts*", SearchOption.AllDirectories))
            used.UnionWith(ScriptKey().Matches(File.ReadAllText(source)).Select(match => match.Groups[1].Value));

        Assert.True(used.Count > 100, "The key scan found too few keys; the patterns may be stale.");
        var missing = used.Where(key => !arabic.ContainsKey(key)).ToArray();
        Assert.True(missing.Length == 0, "Missing Arabic text for: " + string.Join(" | ", missing));
        var broken = arabic
            .Where(entry => string.IsNullOrWhiteSpace(entry.Value)
                || Placeholders().Matches(entry.Key).Count != Placeholders().Matches(entry.Value).Count)
            .Select(entry => entry.Key).ToArray();
        Assert.True(broken.Length == 0, "Empty text or mismatched placeholders for: " + string.Join(" | ", broken));
    }

    private static string WebProjectDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "LastClue.Web");
            if (Directory.Exists(candidate))
                return candidate;
        }

        throw new DirectoryNotFoundException("Could not find src/LastClue.Web above the test output.");
    }

    [GeneratedRegex("""T\["([^"]+)"[\],]""")]
    private static partial Regex ViewKey();

    [GeneratedRegex("""\bt\("([^"]+)"\s*[,)]""")]
    private static partial Regex ScriptKey();

    [GeneratedRegex("""apiMessage\(\w+, "([^"]+)"\)""")]
    private static partial Regex ScriptFallback();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholders();
}
