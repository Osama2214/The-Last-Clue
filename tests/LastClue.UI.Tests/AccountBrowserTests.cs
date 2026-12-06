using LastClue.Infrastructure.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LastClue.UI.Tests;

public sealed class AccountBrowserTests : IClassFixture<BrowserApplication>
{
    private readonly BrowserApplication _app;

    public AccountBrowserTests(BrowserApplication app) => _app = app;

    [SqlBrowserTheory]
    [InlineData(1280, 800)]
    [InlineData(360, 780)]
    public async Task Register_sign_in_show_initials_when_provider_is_blocked_and_sign_out(int width, int height)
    {
        var context = await _app.Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = height }
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.RouteAsync("https://api.dicebear.com/**", route => route.AbortAsync());
            var email = $"{Guid.NewGuid():N}@example.test";
            page.SetDefaultTimeout(6000);
            var registration = await page.GotoAsync(_app.BaseUrl + "/Account/Register");
            Assert.True(registration?.Ok, $"Registration page HTTP status: {registration?.Status} at {page.Url}");
            await page.GetByLabel("Display name").FillAsync("Test Investigator");
            await page.GetByLabel("Email").FillAsync(email);
            await page.GetByLabel("Password", new() { Exact = true }).FillAsync(BrowserApplication.Password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Create account" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Sign in" })).ToBeVisibleAsync();
            // The heading shows before auth.js binds the form; submitting earlier posts the form natively.
            await page.WaitForLoadStateAsync(LoadState.Load);

            await page.GetByLabel("Email").FillAsync(email);
            await page.GetByLabel("Password", new() { Exact = true }).FillAsync("Incorrect8");
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
            await Expect(page.GetByText("Invalid email or password.", new() { Exact = true })).ToBeVisibleAsync();

            await page.GetByLabel("Password", new() { Exact = true }).FillAsync(BrowserApplication.Password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
            await Expect(page.GetByText("Test Investigator", new() { Exact = true })).ToBeVisibleAsync();
            await Expect(page.Locator(".avatar-initials")).ToHaveTextAsync("TI");
            await Expect(page.Locator(".avatar-initials")).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Create Room" })).ToBeVisibleAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));

            await page.GetByRole(AriaRole.Navigation, new() { Name = "Main navigation" })
                .GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Main navigation" }).GetByRole(AriaRole.Link, new() { Name = "Sign in" })).ToHaveAttributeAsync("href", "/Account/Login");
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Enter the investigation" })).ToHaveAttributeAsync("href", "/Account/Register");
        }
        finally
        {
            await context.CloseAsync();
        }
    }

    [SqlBrowserFact]
    public async Task Arabic_switches_the_page_to_right_to_left_and_translates_script_messages()
    {
        var context = await _app.Browser.NewContextAsync();
        try
        {
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout(6000);
            await page.GotoAsync(_app.BaseUrl + "/Account/Login");
            await page.GetByTestId("language-switch").ClickAsync();

            await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "ar");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "سجّل دخول" })).ToBeVisibleAsync();

            // The server message is English; the page script shows the Arabic translation.
            await page.GetByLabel("الإيميل").FillAsync("admin@example.test");
            await page.GetByLabel("الباسورد", new() { Exact = true }).FillAsync("Incorrect8");
            await page.GetByRole(AriaRole.Button, new() { Name = "سجّل دخول" }).ClickAsync();
            await Expect(page.GetByText("الإيميل أو الباسورد غلط.", new() { Exact = true })).ToBeVisibleAsync();

            await page.GetByLabel("الباسورد", new() { Exact = true }).FillAsync(BrowserApplication.Password);
            await page.GetByRole(AriaRole.Button, new() { Name = "سجّل دخول" }).ClickAsync();
            await Expect(page.GetByTestId("nav-profile")).ToHaveTextAsync("الملف الشخصي");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));

            await page.GetByTestId("language-switch").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "ltr");
            await Expect(page.GetByTestId("nav-profile")).ToHaveTextAsync("Profile");
        }
        finally
        {
            await context.CloseAsync();
        }
    }
}

public sealed class SqlBrowserTheoryAttribute : TheoryAttribute
{
    public SqlBrowserTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BrowserApplication.ConnectionVariable)))
            Skip = "Set LAST_CLUE_TEST_SQLSERVER and install Playwright Chromium to run the browser flow.";
    }
}

public sealed class SqlBrowserFactAttribute : FactAttribute
{
    public SqlBrowserFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BrowserApplication.ConnectionVariable)))
            Skip = "Set LAST_CLUE_TEST_SQLSERVER and install Playwright Chromium to run the browser flow.";
    }
}

public sealed class BrowserApplication : IAsyncLifetime
{
    public const string ConnectionVariable = "LAST_CLUE_TEST_SQLSERVER";
    public const string Password = "Browser-test8";
    private WebApplicationFactory<Program>? _factory;
    private IPlaywright? _playwright;
    public IServiceProvider Services => _factory!.Services;
    private IBrowser? _browser;

    public IBrowser Browser => _browser ?? throw new InvalidOperationException("Browser is unavailable.");
    public string BaseUrl { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var connection = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = $"LastClueBrowserTests_{Guid.NewGuid():N}"
        };
        await TestDatabaseSetup.PrepareAsync(connection.ConnectionString);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseEnvironment("Development").ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Default"] = connection.ConnectionString })));
        _factory.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        using var client = _factory.CreateClient();
        BaseUrl = client.BaseAddress!.GetLeftPart(UriPartial.Authority);

        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
        // Creating a fresh database on a busy CI SQL container can take longer than the 30 s default.
        database.SetCommandTimeout(TimeSpan.FromMinutes(3));
        await database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync("admin@example.test", Password);

        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var admin = await users.FindByEmailAsync("admin@example.test")
            ?? throw new InvalidOperationException("The browser test administrator is missing.");
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync(admin.Id);
        await scope.ServiceProvider.GetRequiredService<LastClue.Application.GameState.ICaseLibraryService>()
            .BootstrapAsync(BootstrapRequest(), admin.Id);

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    private static LastClue.Application.GameState.BootstrapRequest BootstrapRequest()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LastClue.sln")))
            directory = directory.Parent;
        var root = directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
        var files = Directory.GetFiles(Path.Combine(root, "data", "cases"), "*.json", SearchOption.AllDirectories);

        var families = files
            .Select(file => (Family: Path.GetFileName(Path.GetDirectoryName(file))!, File: file))
            .GroupBy(item => item.Family)
            .Select(group => new LastClue.Application.GameState.BootstrapFamily(
                group.Key,
                group.Key,
                group.Select(item => new LastClue.Application.GameState.BootstrapVariant(
                    ReadPlayerCount(item.File),
                    ReadLanguage(item.File),
                    File.ReadAllText(item.File))).ToList()))
            .ToList();

        return new LastClue.Application.GameState.BootstrapRequest(families);
    }

    private static int ReadPlayerCount(string path)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("playerCount").GetInt32();
    }

    private static string ReadLanguage(string path)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("language").GetString()!;
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null)
            await _browser.DisposeAsync();
        _playwright?.Dispose();
        if (_factory is not null)
        {
            // Stop the host (and its background workers) before dropping the database;
            // deleting it while the workers still poll fails the class cleanup on CI.
            string? connectionString;
            await using (var scope = _factory.Services.CreateAsyncScope())
                connectionString = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetConnectionString();
            await _factory.DisposeAsync();
            if (!string.IsNullOrWhiteSpace(connectionString))
                await DropDatabaseAsync(connectionString);
        }
    }

    private static async Task DropDatabaseAsync(string connectionString)
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        builder.InitialCatalog = "master";
        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        // Concurrent drops on one server can take longer than the 30-second default.
        command.CommandTimeout = 180;
        command.CommandText =
            "IF DB_ID(@name) IS NOT NULL BEGIN " +
            "DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@name) + N';'; " +
            "EXEC (@sql); END";
        command.Parameters.AddWithValue("@name", database);
        await command.ExecuteNonQueryAsync();
    }
}
