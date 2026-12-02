using LastClue.Application.Admin;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Progress;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

/// <summary>
/// P2-T4-02 to P2-T4-04 and P2-T4-08 — profile, history, leaderboards and settings publishing
/// against SQL Server. Every game is built here so the suite controls the settings versions.
/// </summary>
public sealed class ProgressSqlTests(SqlServerRepositoryFixture fixture) : IClassFixture<SqlServerRepositoryFixture>
{
    private static readonly DateTime Monday = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);

    [SqlServerFact]
    public async Task A_completed_game_counts_once_and_a_cancelled_game_counts_nothing()
    {
        var (player, other) = (await NewUserAsync("profile"), await NewUserAsync("other"));
        await AddGameAsync(GameStatus.Completed, Monday.AddDays(-1), (player, 30), (other, 5));
        await AddGameAsync(GameStatus.Cancelled, Monday.AddDays(-1), (player, 99));

        await using var scope = fixture.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IProfileService>();
        var profile = await profiles.GetMeAsync(player);
        var history = await profiles.GetHistoryAsync(player, 1, 20);

        Assert.Equal(30, profile.TotalPoints);
        Assert.NotNull(profile.RankName);
        Assert.Equal("P", profile.Initials);
        var row = Assert.Single(history.Items);
        Assert.Equal(30, row.Points);
        Assert.Equal($"/games/{row.GameId}/result", row.ResultUrl);
        Assert.Equal(DateTimeKind.Utc, row.CompletedAt.Kind);
    }

    [SqlServerFact]
    public async Task A_new_player_has_an_empty_history_and_zero_points()
    {
        var player = await NewUserAsync("fresh");

        await using var scope = fixture.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IProfileService>();

        Assert.Equal(0, (await profiles.GetMeAsync(player)).TotalPoints);
        var history = await profiles.GetHistoryAsync(player, 1, 20);
        Assert.Empty(history.Items);
        Assert.Equal(0, history.TotalCount);
    }

    [SqlServerFact]
    public async Task History_is_paginated_newest_first_and_never_shows_other_players_games()
    {
        var (player, stranger) = (await NewUserAsync("history"), await NewUserAsync("stranger"));
        var oldest = await AddGameAsync(GameStatus.Completed, Monday.AddDays(-3), (player, 1));
        var middle = await AddGameAsync(GameStatus.Completed, Monday.AddDays(-2), (player, 2));
        var newest = await AddGameAsync(GameStatus.Completed, Monday.AddDays(-1), (player, 3));
        await AddGameAsync(GameStatus.Completed, Monday.AddDays(-1), (stranger, 50));

        await using var scope = fixture.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IProfileService>();
        var first = await profiles.GetHistoryAsync(player, 1, 2);
        var second = await profiles.GetHistoryAsync(player, 2, 2);

        Assert.Equal(3, first.TotalCount);
        Assert.Equal([newest, middle], first.Items.Select(item => item.GameId));
        Assert.Equal([oldest], second.Items.Select(item => item.GameId));
        Assert.DoesNotContain((await profiles.GetHistoryAsync(stranger, 1, 20)).Items,
            item => item.GameId == newest || item.GameId == middle || item.GameId == oldest);
    }

    [SqlServerFact]
    public async Task Weekly_board_uses_the_monday_boundary_skips_cancelled_games_and_breaks_ties_by_user_id()
    {
        var sunday = await NewUserAsync("sunday");
        var mondayA = await NewUserAsync("monday-a");
        var mondayB = await NewUserAsync("monday-b");
        var cancelled = await NewUserAsync("cancelled");
        await AddGameAsync(GameStatus.Completed, Monday.AddSeconds(-1), (sunday, 40));
        await AddGameAsync(GameStatus.Completed, Monday, (mondayA, 20), (mondayB, 20));
        await AddGameAsync(GameStatus.Cancelled, Monday.AddHours(1), (cancelled, 90));
        fixture.Clock.UtcNow = Monday.AddDays(1);

        await using var scope = fixture.CreateScope();
        var boards = scope.ServiceProvider.GetRequiredService<ILeaderboardService>();
        var weekly = await boards.GetAsync(LeaderboardPeriods.Weekly);
        var overall = await boards.GetAsync(LeaderboardPeriods.Overall);

        Assert.Equal(Monday, weekly.WeekStart);
        Assert.Equal(Monday.AddDays(7), weekly.WeekEnd);
        var mine = weekly.Rows.Where(row => row.UserId == mondayA || row.UserId == mondayB
            || row.UserId == sunday || row.UserId == cancelled).ToArray();
        Assert.Equal(
            new[] { mondayA, mondayB }.Order(StringComparer.Ordinal),
            mine.Select(row => row.UserId));
        Assert.True(mine[0].Rank < mine[1].Rank);
        Assert.Contains(overall.Rows, row => row.UserId == sunday && row.Points == 40);
        Assert.DoesNotContain(overall.Rows, row => row.UserId == cancelled);
        Assert.Null(overall.WeekStart);
    }

    [SqlServerFact]
    public async Task An_unknown_period_is_rejected()
    {
        await using var scope = fixture.CreateScope();
        await Assert.ThrowsAsync<ValidationException>(() =>
            scope.ServiceProvider.GetRequiredService<ILeaderboardService>().GetAsync("monthly"));
    }

    [SqlServerFact]
    public async Task Settings_publish_validates_input_creates_the_next_version_and_leaves_running_games_alone()
    {
        var admin = await NewUserAsync("settings-admin");
        var running = await AddGameAsync(GameStatus.Active, null);
        string runningSettings;
        await using (var scope = fixture.CreateScope())
        {
            runningSettings = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games.AsNoTracking()
                .SingleAsync(game => game.Id == running)).SettingsJson;
        }

        var negative = SettingsDefaults.Json.Replace("\"briefing\": 30", "\"briefing\": -5", StringComparison.Ordinal);
        Assert.NotEqual(SettingsDefaults.Json, negative);
        var changed = SettingsDefaults.Json.Replace("\"briefing\": 30", "\"briefing\": 75", StringComparison.Ordinal);

        AdminSettingsDto before, after;
        await using (var scope = fixture.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<IAdminSettingsService>();
            before = await settings.GetCurrentAsync();
            await Assert.ThrowsAsync<ValidationException>(() => settings.PublishAsync(admin, negative));
            await Assert.ThrowsAsync<ValidationException>(() => settings.PublishAsync(admin, "{ not json"));
            after = await settings.PublishAsync(admin, changed);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(before.VersionNo + 1, after.VersionNo);
            Assert.Equal(runningSettings, (await db.Games.AsNoTracking().SingleAsync(game => game.Id == running)).SettingsJson);
            var version = await db.SettingsVersions.AsNoTracking().SingleAsync(item => item.VersionNo == after.VersionNo);
            Assert.True(await db.RankDefinitions.AnyAsync(rank => rank.SettingsVersionId == version.Id));
            var audit = await db.AdminAudit.AsNoTracking().SingleAsync(entry => entry.EntityId == version.Id.ToString());
            Assert.Equal("settings-publish", audit.Action);
            Assert.Equal(admin, audit.ActorId);
        }
    }

    private async Task<string> NewUserAsync(string name)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = GameTestSeed.NewUser(name, fixture.Clock.UtcNow);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    /// <summary>Adds a game whose players each scored the given delta.</summary>
    private async Task<Guid> AddGameAsync(GameStatus status, DateTime? completedAt, params (string UserId, int Delta)[] scores)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settingsId = await EnsureSettingsAsync(scope);
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = "p-" + Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Active,
            CreatedAt = fixture.Clock.UtcNow,
            StateVersion = 1
        };
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.Id,
            Number = 1,
            Status = status,
            Round = 1,
            Phase = Phase.Accusation,
            SettingsVersionId = settingsId,
            SettingsJson = SettingsDefaults.Json,
            StateVersion = 1,
            CreatedAt = (completedAt ?? fixture.Clock.UtcNow).AddMinutes(-30),
            CompletedAt = status is GameStatus.Completed or GameStatus.Cancelled ? completedAt : null,
            Outcome = status == GameStatus.Completed ? Outcome.DetectivesWin : null,
            CancellationReason = status == GameStatus.Cancelled ? "test" : null
        };
        db.Rooms.Add(room);
        db.Games.Add(game);
        foreach (var (userId, delta) in scores)
        {
            db.GamePlayers.Add(GameTestSeed.Player(game.Id, userId, GameRole.Innocent, "c-" + userId[..6]));
            db.ScoreEntries.Add(new ScoreEntry
            {
                Id = Guid.NewGuid(),
                GameId = game.Id,
                UserId = userId,
                EventKey = "test:" + userId,
                Delta = delta,
                CompletedAt = completedAt ?? fixture.Clock.UtcNow
            });
        }

        await db.SaveChangesAsync();
        return game.Id;
    }

    private async Task<Guid> EnsureSettingsAsync(AsyncServiceScope scope)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var existing = await db.SettingsVersions.AsNoTracking()
            .OrderByDescending(version => version.VersionNo).FirstOrDefaultAsync();
        if (existing is not null)
            return existing.Id;

        var admin = GameTestSeed.NewUser("seed-admin", fixture.Clock.UtcNow);
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<IAdminSettingsService>().PublishAsync(admin.Id, SettingsDefaults.Json);
        return (await db.SettingsVersions.AsNoTracking().SingleAsync()).Id;
    }
}
