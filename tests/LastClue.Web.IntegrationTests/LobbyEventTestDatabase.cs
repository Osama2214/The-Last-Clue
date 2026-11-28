using LastClue.Infrastructure.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// A disposable SQL Server database hosting the real web pipeline (migrations applied),
/// with the lobby presence watcher disabled so that tests decide which component
/// publishes each event - the watcher itself is exercised explicitly in its own test.
/// </summary>
public sealed class LobbyEventTestDatabase : IAsyncLifetime
{
    public const string Password = "Lobby-test8";

    private WebApplicationFactory<Program>? _factory;

    public WebApplicationFactory<Program> Factory =>
        _factory ?? throw new InvalidOperationException("SQL test database is unavailable.");

    public HttpClient CreateClient() => Factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(SqlServerFactAttribute.ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var connection = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = $"LastClueLobbyEventTests_{Guid.NewGuid():N}"
        };
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = connection.ConnectionString,
                    ["Lobby:PresenceWatcher:Enabled"] = "false"
                })));

        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        // Registration assigns the Player role, so the Identity roles must exist.
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync("lobby-admin@example.test", Password);
    }

    public async Task DisposeAsync()
    {
        if (_factory is null)
            return;

        await using var factory = _factory;
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
    }
}
