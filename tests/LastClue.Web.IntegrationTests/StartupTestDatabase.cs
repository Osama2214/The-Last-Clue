using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LastClue.Application.Cases;
using LastClue.Application.GameState;
using LastClue.Infrastructure.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// A disposable SQL Server database with the web host, the generation worker disabled and the
/// provider/random replaced by deterministic fakes. Tests call the processor directly so
/// startup does not depend on a background polling race.
/// </summary>
public sealed partial class StartupTestDatabase : IAsyncLifetime
{
    public const string AdminEmail = "admin@example.test";
    public const string Password = "Startup-test8";

    private WebApplicationFactory<Program>? _factory;

    public FakeCaseProvider Provider { get; } = new();
    public FakeRandom Random { get; } = new();
    public string AdminId { get; private set; } = string.Empty;

    public WebApplicationFactory<Program> Factory =>
        _factory ?? throw new InvalidOperationException("SQL test database is unavailable.");

    public HttpClient CreateClient(bool handleCookies = true) => Factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = handleCookies
    });

    public AsyncServiceScope CreateScope() =>
        (_factory ?? throw new InvalidOperationException("SQL test database is unavailable."))
            .Services.CreateAsyncScope();

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(SqlServerFactAttribute.ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var connection = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = $"LastClueStartupTests_{Guid.NewGuid():N}"
        };

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = connection.ConnectionString,
                    ["AiProvider:Enabled"] = "false",
                    ["AiProvider:KnownOutage"] = "true",
                    ["Generation:Worker:Enabled"] = "false",
                    ["Outbox:Dispatcher:Enabled"] = "false",
                    ["Lobby:PresenceWatcher:Enabled"] = "false"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(Provider);
                services.AddSingleton<ICaseProvider>(Provider);
                services.AddSingleton(Random);
                services.AddSingleton<IRandom>(Random);
            });
        });

        await using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(AdminEmail, Password);

        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var admin = await users.FindByEmailAsync(AdminEmail) ?? throw new InvalidOperationException("Admin missing.");
        AdminId = admin.Id;
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync(AdminId);
    }

    public async Task DisposeAsync()
    {
        if (_factory is null)
            return;

        await using var factory = _factory;
        await using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
    }

    public async Task<AppUser> CreateUserAsync(string displayName)
    {
        await using var scope = CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var email = $"startup-{Guid.NewGuid():N}@example.test";
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            DisplayName = displayName,
            AvatarSeed = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTime.UtcNow
        };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, AccountIdentity.Player)).Succeeded);
        return user;
    }

    public async Task SignInAsync(HttpClient client, string email)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, "/api/v1/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public async Task<JsonElement> CreateRoomAsync(HttpClient client, string language)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, "/api/v1/rooms", new { language });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<JsonElement> JoinAsync(HttpClient client, string code)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Post, "/api/v1/rooms/join", new { code });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task ReadyAsync(HttpClient client, Guid roomId, bool ready)
    {
        using var response = await AccountRequests.WriteAsync(
            client, HttpMethod.Put, $"/api/v1/rooms/{roomId}/ready", new { isReady = ready });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public string ConnectPresence(Guid roomId, string userId)
    {
        var presence = Factory.Services.GetRequiredService<LastClue.Application.Rooms.LobbyPresence>();
        var connectionId = "test-" + Guid.NewGuid().ToString("N");
        presence.Connect(roomId, userId, connectionId);
        return connectionId;
    }

    public void DisconnectPresence(Guid roomId, string userId, string connectionId)
    {
        var presence = Factory.Services.GetRequiredService<LastClue.Application.Rooms.LobbyPresence>();
        presence.Disconnect(roomId, userId, connectionId);
    }

    public async Task<HttpResponseMessage> StartAsync(HttpClient client, Guid roomId, Guid idempotencyKey)
    {
        using var home = await client.GetAsync("/");
        home.EnsureSuccessStatusCode();
        var html = await home.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "csrf-token\" content=\"([^\"]+)\"").Groups[1].Value;
        Assert.True(token.Length > 0);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/rooms/{roomId}/start");
        request.Headers.Add("X-CSRF-TOKEN", WebUtility.HtmlDecode(token));
        request.Headers.Add("Idempotency-Key", idempotencyKey.ToString("D"));
        return await client.SendAsync(request);
    }

    public async Task<int> ProcessAsync()
    {
        await using var scope = CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IGenerationJobProcessor>()
            .ProcessDueJobsAsync(CancellationToken.None);
    }

    public async Task<LastClue.Application.GameState.BootstrapResult> BootstrapAsync()
    {
        var request = BootstrapRequestFromData();
        await using var scope = CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICaseLibraryService>()
            .BootstrapAsync(request, AdminId, CancellationToken.None);
    }

    public BootstrapRequest CreateBootstrapRequest() => BootstrapRequestFromData();

    private static BootstrapRequest BootstrapRequestFromData()
    {
        var root = RepositoryRoot();
        var files = Directory.GetFiles(Path.Combine(root, "data", "cases"), "*.json", SearchOption.AllDirectories);
        var families = files
            .Select(file => (Family: Path.GetFileName(Path.GetDirectoryName(file))!, File: file))
            .GroupBy(item => item.Family)
            .Select(group => new BootstrapFamily(
                group.Key,
                group.Key,
                group.Select(item => new BootstrapVariant(
                    ReadPlayerCount(item.File),
                    ReadLanguage(item.File),
                    File.ReadAllText(item.File))).ToList()))
            .ToList();

        return new BootstrapRequest(families);
    }

    private static int ReadPlayerCount(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("playerCount").GetInt32();
    }

    private static string ReadLanguage(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("language").GetString()!;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LastClue.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    public sealed class FakeCaseProvider : ICaseProvider
    {
        public ProviderResult Next { get; set; } = ProviderResult.Fail(ProviderFailureKind.Outage, "test-outage");

        public Task<ProviderResult> GenerateAsync(CaseRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Next);
    }

    public sealed class FakeRandom : IRandom
    {
        public int Index { get; set; }

        public int NextInt(int exclusiveUpperBound) => Index % exclusiveUpperBound;
    }
}
