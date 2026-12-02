using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

/// <summary>
/// P2-T3-01 through P2-T3-06 — game presence, shared pause, departure rules, grace expiry and
/// restart recovery against SQL Server. The suite skips unless LAST_CLUE_TEST_SQLSERVER is set.
/// </summary>
public sealed class ReconnectDepartureSqlTests(SqlServerRepositoryFixture fixture)
    : IClassFixture<SqlServerRepositoryFixture>
{
    [SqlServerFact]
    public async Task A_second_tab_changes_nothing_and_closing_one_tab_keeps_the_member_connected()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-1", CancellationToken.None);
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-2", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.PlayerConnections.CountAsync(connection =>
                connection.GameId == game.GameId && connection.UserId == game.Innocent1Id && connection.ClosedAt == null));
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(2L, row.StateVersion);
            Assert.Null(row.PauseStartedAt);
        }

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-1", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            Assert.False(player.GraceUsed);
            Assert.Null(player.GraceUntil);
            Assert.Equal(1, await db.PlayerConnections.CountAsync(connection =>
                connection.GameId == game.GameId && connection.UserId == game.Innocent1Id && connection.ClosedAt == null));
        }

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-2", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            Assert.NotNull(row.PauseStartedAt);
            Assert.True(player.GraceUsed);
            Assert.NotNull(player.GraceUntil);
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId
                && message.EventType == GameEvents.ConnectionStatusChanged
                && message.PayloadJson.Contains("\"state\":\"Reconnecting\"")));
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.PhaseChanged));
        }
    }

    [SqlServerFact]
    public async Task Reconnect_inside_the_window_clears_grace_and_resumes_the_shared_clock()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        var deadline = await DeadlineAsync(game.GameId);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-1", CancellationToken.None);
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-1", CancellationToken.None);
        }

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(20);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-tab-2", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            Assert.Null(row.PauseStartedAt);
            Assert.Null(player.GraceUntil);
            Assert.True(player.GraceUsed);
            Assert.Equal(deadline.AddSeconds(20), row.PhaseEndsAt);
            Assert.Equal(2, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.PhaseChanged));
        }
    }

    [SqlServerFact]
    public async Task Overlapping_graces_pause_once_and_resume_once()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        var deadline = await DeadlineAsync(game.GameId);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-1", CancellationToken.None);
            await presence.RegisterAsync(game.GameId, game.Innocent2Id, $"{game.GameId:N}-b-1", CancellationToken.None);
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-1", CancellationToken.None);
            await presence.CloseAsync(game.GameId, game.Innocent2Id, $"{game.GameId:N}-b-1", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.NotNull(row.PauseStartedAt);
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.PhaseChanged));
        }

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(30);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-2", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.NotNull(row.PauseStartedAt);
        }

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(15);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent2Id, $"{game.GameId:N}-b-2", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Null(row.PauseStartedAt);
            Assert.Equal(deadline.AddSeconds(45), row.PhaseEndsAt);
            Assert.Equal(2, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.PhaseChanged));
        }
    }

    [SqlServerFact]
    public async Task Repeat_loss_after_the_window_depares_the_player()
    {
        var game = await GameTestSeed.CreateAsync(fixture);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-1", CancellationToken.None);
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-1", CancellationToken.None);
            // A slow return spends the window; a quick refresh would give it back.
            fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(GameRules.QuickReconnectSeconds + 5);
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-2", CancellationToken.None);
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-2", CancellationToken.None);
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            Assert.NotNull(player.DepartedAt);
            Assert.False(player.IsActive);
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId
                && message.EventType == GameEvents.ConnectionStatusChanged
                && message.PayloadJson.Contains("\"state\":\"Inactive\"")
                && message.PayloadJson.Contains("\"reason\":\"repeat-loss\"")));
        }
    }

    [SqlServerFact]
    public async Task Innocent_departure_continues_the_same_game()
    {
        var game = await GameTestSeed.CreateAsync(fixture);

        DepartureResult result;
        await using (var scope = fixture.CreateScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<IDepartureService>()
                .DepartAsync(game.GameId, game.Innocent1Id, DepartureReason.Deliberate);
        }

        Assert.True(result.Departed);
        Assert.False(result.Cancelled);

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            Assert.Equal(GameStatus.Active, row.Status);
            Assert.NotNull(player.DepartedAt);
            Assert.False(player.IsActive);
            Assert.Equal(0, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.GameCancelled));
        }
    }

    [SqlServerFact]
    public async Task Essential_departure_cancels_without_points_or_a_solution()
    {
        foreach (var role in new[] { GameRole.Criminal, GameRole.Detective })
        {
            var game = await GameTestSeed.CreateAsync(fixture);
            var userId = role == GameRole.Criminal ? game.CriminalId : game.Detective1Id;

            DepartureResult result;
            await using (var scope = fixture.CreateScope())
            {
                result = await scope.ServiceProvider.GetRequiredService<IDepartureService>()
                    .DepartAsync(game.GameId, userId, DepartureReason.Deliberate);
            }

            Assert.True(result.Departed);
            Assert.True(result.Cancelled);

            await using (var scope = fixture.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
                Assert.Equal(GameStatus.Cancelled, row.Status);
                Assert.Equal(0, await db.ScoreEntries.CountAsync(entry => entry.GameId == game.GameId));
                Assert.Equal(0, await db.PendingScoreEvents.CountAsync(entry => entry.GameId == game.GameId));
                var payload = await db.OutboxMessages
                    .Where(message => message.GameId == game.GameId && message.EventType == GameEvents.GameCancelled)
                    .Select(message => message.PayloadJson)
                    .SingleAsync();
                Assert.DoesNotContain("hinge pin", payload, StringComparison.Ordinal);
            }
        }
    }

    [SqlServerFact]
    public async Task Spectator_departure_has_no_effect()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var player = await db.GamePlayers.SingleAsync(item =>
                item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            player.IsArrested = true;
            await db.SaveChangesAsync();
        }

        DepartureResult result;
        await using (var scope = fixture.CreateScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<IDepartureService>()
                .DepartAsync(game.GameId, game.Innocent1Id, DepartureReason.Deliberate);
        }

        Assert.False(result.Departed);
        Assert.False(result.Cancelled);

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(GameStatus.Active, row.Status);
        }
    }

    [SqlServerFact]
    public async Task Grace_expiry_depares_once_and_refuses_a_late_reconnect()
    {
        var game = await GameTestSeed.CreateAsync(fixture);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-1", CancellationToken.None);
            await presence.CloseAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-a-1", CancellationToken.None);
        }

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(GameRules.ReconnectGraceSeconds + 1);

        int processed;
        await using (var scope = fixture.CreateScope())
        {
            processed = await scope.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>()
                .ProcessDueAsync();
        }

        // Other tests share this database, so count at least this game; the checks below verify it.
        Assert.True(processed >= 1);

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var player = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Innocent1Id);
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.NotNull(player.DepartedAt);
            Assert.False(player.IsActive);
            Assert.Null(row.PauseStartedAt);
        }

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await Assert.ThrowsAsync<ForbiddenException>(() =>
                presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-late", CancellationToken.None));
        }

        long versionBefore;
        await using (var scope = fixture.CreateScope())
        {
            versionBefore = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games.AsNoTracking()
                .SingleAsync(item => item.Id == game.GameId)).StateVersion;
            await scope.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync();
        }

        // A second pass must not depart the player again. Other tests share this database,
        // so check this game's version instead of the processed count.
        await using (var scope = fixture.CreateScope())
        {
            var after = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Games.AsNoTracking()
                .SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(versionBefore, after.StateVersion);
        }
    }

    [SqlServerFact]
    public async Task Recovery_closes_stale_connections_and_starts_grace_for_disconnected_players()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Innocent1Id, $"{game.GameId:N}-old-1", CancellationToken.None);
            await presence.RegisterAsync(game.GameId, game.CriminalId, $"{game.GameId:N}-old-2", CancellationToken.None);
        }

        RecoveryReport report;
        await using (var scope = fixture.CreateScope())
        {
            report = await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        Assert.Equal(1, report.ActiveGames);
        Assert.True(report.PresenceChanges >= 2);

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.PlayerConnections.CountAsync(connection =>
                connection.GameId == game.GameId && connection.ClosedAt == null));
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.NotNull(row.PauseStartedAt);
            Assert.True(await db.GamePlayers.AllAsync(player =>
                player.GameId != game.GameId || player.GraceUntil != null));
        }
    }

    [SqlServerFact]
    public async Task Two_page_refreshes_keep_the_player_in_the_game()
    {
        var game = await GameTestSeed.CreateAsync(fixture);

        await using (var scope = fixture.CreateScope())
        {
            var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
            await presence.RegisterAsync(game.GameId, game.Detective1Id, $"{game.GameId:N}-tab-1", CancellationToken.None);
        }

        for (var refresh = 1; refresh <= 2; refresh++)
        {
            await using (var scope = fixture.CreateScope())
            {
                var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
                await presence.CloseAsync(game.GameId, game.Detective1Id, $"{game.GameId:N}-tab-{refresh}", CancellationToken.None);
            }

            fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(2);

            await using (var scope = fixture.CreateScope())
            {
                var presence = scope.ServiceProvider.GetRequiredService<IGamePresenceService>();
                await presence.RegisterAsync(game.GameId, game.Detective1Id, $"{game.GameId:N}-tab-{refresh + 1}", CancellationToken.None);
            }
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            var detective = await db.GamePlayers.AsNoTracking()
                .SingleAsync(item => item.GameId == game.GameId && item.UserId == game.Detective1Id);
            Assert.Equal(GameStatus.Active, row.Status);
            Assert.Null(row.PauseStartedAt);
            Assert.Null(detective.DepartedAt);
            Assert.False(detective.GraceUsed);
            Assert.Equal(2, detective.QuickReconnects);
        }
    }

    [SqlServerFact]
    public async Task Recovery_does_not_depart_a_player_who_already_used_grace()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        await using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            var detective = await db.GamePlayers.SingleAsync(player =>
                player.GameId == game.GameId && player.UserId == game.Detective1Id);
            detective.GraceUsed = true;
            await db.SaveChangesAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        // A server restart is not the detective's loss: the game keeps going and the detective
        // gets a window to reconnect without spending anything new.
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(GameStatus.Active, row.Status);
            var detective = await db.GamePlayers.AsNoTracking().SingleAsync(player =>
                player.GameId == game.GameId && player.UserId == game.Detective1Id);
            Assert.Null(detective.DepartedAt);
            Assert.NotNull(detective.GraceUntil);
            Assert.True(detective.GraceUsed);
            var innocent = await db.GamePlayers.AsNoTracking().SingleAsync(player =>
                player.GameId == game.GameId && player.UserId == game.Innocent1Id);
            Assert.False(innocent.GraceUsed);
        }

        // A second restart while those windows are still open must keep the game too.
        await using (var scope = fixture.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(GameStatus.Active, row.Status);
        }
    }

    [SqlServerFact]
    public async Task Recovery_requeues_only_expired_job_leases()
    {
        var expiredGame = await GameTestSeed.CreateAsync(fixture, status: GameStatus.Starting);
        var liveGame = await GameTestSeed.CreateAsync(fixture, status: GameStatus.Starting);
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = fixture.Clock.UtcNow;
            db.GenerationJobs.AddRange(
                new GenerationJob
                {
                    Id = Guid.NewGuid(), GameId = expiredGame.GameId, RequestId = Guid.NewGuid(),
                    Status = JobStatus.Running, DeadlineAt = now.AddMinutes(1),
                    LeaseOwner = "dead-worker", LeaseUntil = now.AddSeconds(-1), Attempts = 1
                },
                new GenerationJob
                {
                    Id = Guid.NewGuid(), GameId = liveGame.GameId, RequestId = Guid.NewGuid(),
                    Status = JobStatus.Running, DeadlineAt = now.AddMinutes(1),
                    LeaseOwner = "live-worker", LeaseUntil = now.AddSeconds(30), Attempts = 1
                });
            await db.SaveChangesAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expired = await db.GenerationJobs.AsNoTracking()
                .SingleAsync(job => job.GameId == expiredGame.GameId);
            var live = await db.GenerationJobs.AsNoTracking()
                .SingleAsync(job => job.GameId == liveGame.GameId);
            Assert.Equal(JobStatus.Pending, expired.Status);
            Assert.Null(expired.LeaseOwner);
            Assert.Equal(JobStatus.Running, live.Status);
            Assert.Equal("live-worker", live.LeaseOwner);
        }
    }

    [SqlServerFact]
    public async Task Recovery_cancels_an_active_game_without_its_case_snapshot()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.GameCases.Where(caseRow => caseRow.GameId == game.GameId).ExecuteDeleteAsync();
        }

        RecoveryReport report;
        await using (var scope = fixture.CreateScope())
        {
            report = await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        // Other tests share this database, so require at least this game; the checks below verify it.
        Assert.True(report.GamesCancelled >= 1);

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(GameStatus.Cancelled, row.Status);
            Assert.Equal(0, await db.ScoreEntries.CountAsync(entry => entry.GameId == game.GameId));
        }
    }

    [SqlServerFact]
    public async Task Recovery_during_finalization_applies_the_result_once()
    {
        var game = await GameTestSeed.CreateAsync(
            fixture,
            phase: Phase.Accusation,
            deadline: fixture.Clock.UtcNow.AddSeconds(-1));
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.SingleAsync(item => item.Id == game.GameId);
            row.Round = 3;
            await db.SaveChangesAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.AsNoTracking()
                .Include(item => item.Players)
                .SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(GameStatus.Completed, row.Status);
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.GameCompleted));
            var entries = await db.ScoreEntries.AsNoTracking()
                .Where(entry => entry.GameId == game.GameId)
                .ToListAsync();
            var detectives = row.Players.Count(player => player.Role == GameRole.Detective);
            Assert.Equal(detectives + 1, entries.Select(entry => entry.UserId).Distinct().Count());
        }

        await using (var scope = fixture.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRecoveryService>().RecoverAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.GameCompleted));
        }
    }

    private async Task<DateTime> DeadlineAsync(Guid gameId)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Games.AsNoTracking().Where(item => item.Id == gameId).Select(item => item.PhaseEndsAt!.Value)
            .SingleAsync();
    }
}
