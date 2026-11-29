using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

public sealed class AchievementServiceSqlTests(SqlServerRepositoryFixture fixture)
    : IClassFixture<SqlServerRepositoryFixture>
{
    [SqlServerFact]
    public async Task Completed_games_award_each_achievement_once_and_cancelled_games_award_nothing()
    {
        var (settingsId, detective, criminal, innocent) = await SeedAsync();

        // A cancelled game counts for nothing.
        var cancelled = await AddGameAsync(settingsId, GameStatus.Cancelled, null, detective, criminal, innocent);
        Assert.Equal(0, await EvaluateAsync(cancelled));
        Assert.Empty(await AwardsAsync());

        // Detectives win: everyone completes a case, the detective also wins one.
        var first = await AddGameAsync(settingsId, GameStatus.Completed, Outcome.DetectivesWin, detective, criminal, innocent);
        Assert.Equal(4, await EvaluateAsync(first));
        Assert.Equal(
            new[] { $"{criminal}:first-case", $"{detective}:first-case", $"{detective}:first-detective-win", $"{innocent}:first-case" }
                .Order().ToArray(),
            (await AwardsAsync()).Order().ToArray());

        // A retry awards nothing again.
        Assert.Equal(0, await EvaluateAsync(first));
        Assert.Equal(4, (await AwardsAsync()).Count);

        // A later criminal win adds only the criminal's new achievement.
        var second = await AddGameAsync(settingsId, GameStatus.Completed, Outcome.CriminalWin, detective, criminal, innocent);
        Assert.Equal(1, await EvaluateAsync(second));
        Assert.Contains($"{criminal}:first-criminal-win", await AwardsAsync());
        Assert.Equal(5, (await AwardsAsync()).Count);
    }

    private async Task<int> EvaluateAsync(Guid gameId)
    {
        await using var scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAchievementService>().EvaluateAsync(gameId);
    }

    private async Task<List<string>> AwardsAsync()
    {
        await using var scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PlayerAchievements
            .Select(award => award.UserId + ":" + award.AchievementCode).ToListAsync();
    }

    private async Task<(Guid SettingsId, string Detective, string Criminal, string Innocent)> SeedAsync()
    {
        var users = new[] { "Detective", "Criminal", "Innocent" }
            .Select(name => new AppUser { DisplayName = name, CreatedAt = DateTime.UtcNow }).ToArray();
        await using (var scope = fixture.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            database.Users.AddRange(users);
            await database.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync(users[0].Id);
        }

        await using var reader = fixture.CreateScope();
        var settingsId = await reader.ServiceProvider.GetRequiredService<AppDbContext>().SettingsVersions
            .Select(version => version.Id).SingleAsync();
        return (settingsId, users[0].Id, users[1].Id, users[2].Id);
    }

    private async Task<Guid> AddGameAsync(Guid settingsId, GameStatus status, Outcome? outcome,
        string detective, string criminal, string innocent)
    {
        await using var scope = fixture.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var room = new Room
        {
            Id = Guid.NewGuid(), Code = Guid.NewGuid().ToString("N")[..10], Language = "en",
            Status = RoomStatus.Closed, CreatedAt = DateTime.UtcNow
        };
        var game = new Game
        {
            Id = Guid.NewGuid(), RoomId = room.Id, SettingsVersionId = settingsId, Number = 1, Status = status,
            Phase = Phase.Accusation, Round = 3, SettingsJson = "{}", CreatedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow, Outcome = outcome,
            CancellationReason = status == GameStatus.Cancelled ? "test" : null
        };
        database.Rooms.Add(room);
        database.Games.Add(game);
        database.GamePlayers.AddRange(
            new GamePlayer { GameId = game.Id, UserId = detective, Role = GameRole.Detective },
            new GamePlayer { GameId = game.Id, UserId = criminal, Role = GameRole.Criminal },
            new GamePlayer { GameId = game.Id, UserId = innocent, Role = GameRole.Innocent });
        await database.SaveChangesAsync();
        return game.Id;
    }
}
