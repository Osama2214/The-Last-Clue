using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using LastClue.Infrastructure.Persistence;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// Drops a test database after its web host has stopped. Deleting it while the host's
/// background workers still poll the database fails the class cleanup on busy CI runners.
/// </summary>
internal static class TestDatabaseCleanup
{
    private static readonly SemaphoreSlim DropLock = new(1, 1);

    public static async Task DisposeAndDropAsync(WebApplicationFactory<Program> factory)
    {
        string? connectionString;
        await using (var scope = factory.Services.CreateAsyncScope())
            connectionString = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetConnectionString();

        await factory.DisposeAsync();
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await DropLock.WaitAsync();
        try
        {
            await DropAsync(connectionString);
        }
        finally
        {
            DropLock.Release();
        }
    }

    private static async Task DropAsync(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        builder.InitialCatalog = "master";
        SqlConnection.ClearAllPools();

        await using var connection = new SqlConnection(builder.ConnectionString);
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
