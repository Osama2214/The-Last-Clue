using LastClue.Application.Security;
using LastClue.Infrastructure;
using LastClue.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// A disposable SQL Server database with the infrastructure registrations the dispatcher
/// needs, but without a web host: the batch processor is constructed directly in tests.
/// Skipped entirely when LAST_CLUE_TEST_SQLSERVER is not set.
/// </summary>
public sealed class OutboxTestDatabase : IAsyncLifetime
{
    private ServiceProvider? _services;

    public AsyncServiceScope CreateScope() =>
        (_services ?? throw new InvalidOperationException("SQL test database is unavailable."))
            .CreateAsyncScope();

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(SqlServerFactAttribute.ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var connection = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = $"LastClueOutboxTests_{Guid.NewGuid():N}"
        };
        await TestDatabaseSetup.PrepareAsync(connection.ConnectionString);
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connection.ConnectionString));
        services.AddInfrastructure();
        // Program.cs owns this registration in the web host; the dispatcher depends on it.
        services.AddScoped<IGameAuthorization, GameAuthorization>();
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_services is null)
            return;

        await using var services = _services;
        await using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
    }
}
