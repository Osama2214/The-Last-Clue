using LastClue.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// Creates and migrates a test database before its web host starts. If the host started first,
/// its background workers would poll a database that does not exist yet and back off for up to
/// 30 s, so the first realtime test of a class could miss its events on a slow CI runner.
/// Creation is serialized because parallel CREATE DATABASE calls time out on small SQL containers.
/// </summary>
internal static class TestDatabaseSetup
{
    private static readonly SemaphoreSlim CreateLock = new(1, 1);
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    public static async Task PrepareAsync(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var name = builder.InitialCatalog;
        builder.InitialCatalog = "master";

        await CreateLock.WaitAsync();
        try
        {
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"IF DB_ID(@name) IS NULL EXEC('CREATE DATABASE [' + @name + ']')";
            command.Parameters.AddWithValue("@name", name);
            command.CommandTimeout = (int)Timeout.TotalSeconds;
            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            CreateLock.Release();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connectionString).Options;
        await using var context = new AppDbContext(options);
        context.Database.SetCommandTimeout(Timeout);
        await context.Database.MigrateAsync();
    }
}
