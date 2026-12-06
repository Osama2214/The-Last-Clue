using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

/// <summary>
/// P2-T2-01/02/04/05/06/07/08 — the accusation, arrest, outcome, finalization, cancellation and
/// result flows against SQL Server. The suite skips unless LAST_CLUE_TEST_SQLSERVER is set.
/// </summary>
public sealed class AccusationSqlTests(SqlServerRepositoryFixture fixture)
    : IClassFixture<SqlServerRepositoryFixture>
{
    private static int _settingsVersion;

    private const string CaseJson = """
        {
          "language": "en",
          "playerCount": 4,
          "briefing": "The harbor log disappeared from a locked case.",
          "characters": [
            { "key": "curator", "name": "Nadia", "roleDescription": "Curator" },
            { "key": "technician", "name": "Karim", "roleDescription": "Technician" },
            { "key": "archivist", "name": "Lina", "roleDescription": "Archivist" }
          ],
          "criminalKey": "archivist",
          "scripts": {
            "curator": "You locked the case.",
            "technician": "You repaired the west entrance.",
            "archivist": "You removed the hinge pin."
          },
          "timeline": [
            { "time": "08:35", "event": "The curator locks the case." },
            { "time": "08:42", "event": "The archivist lifts the lid." }
          ],
          "solution": "Lina used the loose hinge pin to open the case without breaking the lock.",
          "clues": [
            { "key": "sealed-key", "round": 1, "audience": "Public", "body": "The key seal is intact." },
            { "key": "hinge-mark", "round": 2, "audience": "Detectives", "body": "A fresh scrape crosses the hinge pin." },
            { "key": "trolley-record", "round": 3, "audience": "Public", "body": "The trolley record places Lina at the case." }
          ]
        }
        """;

    [SqlServerFact]
    public async Task A_vote_is_recorded_once_and_cannot_be_edited()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();
        var key = Guid.NewGuid();
        var input = Vote(game.Innocent1Id);

        var first = await service.VoteAsync(game.GameId, game.Detective1Id, key, input);
        Assert.Equal(200, first.StatusCode);
        Assert.Equal(game.Innocent1Id, first.Body.GetProperty("vote").GetProperty("targetUserId").GetString());

        var replay = await service.VoteAsync(game.GameId, game.Detective1Id, key, input);
        Assert.Equal(first.Body.GetRawText(), replay.Body.GetRawText());

        var edit = await Assert.ThrowsAsync<ConflictException>(() =>
            service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.CriminalId)));
        Assert.Equal(DomainErrorCode.Duplicate, edit.Code);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.AccusationVotes.CountAsync(vote => vote.GameId == game.GameId));
        Assert.Equal(0, await db.Arrests.CountAsync(arrest => arrest.GameId == game.GameId));
        Assert.Equal((byte)0, (await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId)).AccusationsUsed);
    }

    [SqlServerFact]
    public async Task A_detective_cannot_be_a_vote_target()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Detective2Id!)));
    }

    [SqlServerFact]
    public async Task An_arrested_target_is_rejected()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2);
        await using (var seed = fixture.CreateScope())
        {
            var seedDb = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            var arrested = await seedDb.GamePlayers.SingleAsync(player =>
                player.GameId == game.GameId && player.UserId == game.Innocent1Id);
            arrested.IsArrested = true;
            await seedDb.SaveChangesAsync();
        }

        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id)));
    }

    [SqlServerFact]
    public async Task A_third_accusation_is_rejected()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2, accusationsUsed: 2);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id)));
        Assert.Equal(DomainErrorCode.Duplicate, exception.Code);
    }

    [SqlServerFact]
    public async Task Different_votes_create_no_arrest_and_use_no_accusation()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        var first = await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id));
        Assert.Equal(200, first.StatusCode);
        Assert.Equal(JsonValueKind.Null, first.Body.GetProperty("arrest").ValueKind);

        var second = await service.VoteAsync(game.GameId, game.Detective2Id!, Guid.NewGuid(), Vote(game.Innocent2Id));
        Assert.Equal(200, second.StatusCode);
        Assert.Equal(JsonValueKind.Null, second.Body.GetProperty("arrest").ValueKind);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.AccusationVotes.CountAsync(vote => vote.GameId == game.GameId));
        Assert.Equal(0, await db.Arrests.CountAsync(arrest => arrest.GameId == game.GameId));
        var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(Phase.Accusation, row.Phase);
        Assert.Equal((byte)1, row.Round);
        Assert.Equal((byte)0, row.AccusationsUsed);

        // The phase stays open until its deadline; when the deadline passes the round advances
        // without an arrest and without consuming an accusation.
        await using (var advance = fixture.CreateScope())
        {
            var advanceDb = advance.ServiceProvider.GetRequiredService<AppDbContext>();
            var due = await advanceDb.Games.SingleAsync(item => item.Id == game.GameId);
            due.PhaseEndsAt = fixture.Clock.UtcNow.AddSeconds(-1);
            await advanceDb.SaveChangesAsync();
            Assert.Equal(1, await advance.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync());
        }

        await using var after = fixture.CreateScope();
        var advanced = await after.ServiceProvider.GetRequiredService<AppDbContext>()
            .Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal((byte)2, advanced.Round);
        Assert.Equal(Phase.Briefing, advanced.Phase);
        Assert.Equal((byte)0, advanced.AccusationsUsed);
    }

    [SqlServerFact]
    public async Task Matching_votes_resolve_one_arrest_and_stage_the_wrong_arrest_scores()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id));
        var second = await service.VoteAsync(game.GameId, game.Detective2Id!, Guid.NewGuid(), Vote(game.Innocent1Id));

        // Matching votes open a trial; nobody is arrested until the verdict.
        Assert.Equal(JsonValueKind.Null, second.Body.GetProperty("arrest").ValueKind);
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var arrest = await db.Arrests.SingleAsync(item => item.GameId == game.GameId);
        Assert.Equal((byte)1, arrest.Round);
        Assert.Equal(game.Innocent1Id, arrest.TargetId);
        Assert.False(arrest.IsCriminal);
        Assert.True((await db.GamePlayers.SingleAsync(player =>
            player.GameId == game.GameId && player.UserId == game.Innocent1Id)).IsArrested);
        Assert.Equal((byte)1, (await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId)).AccusationsUsed);

        var pending = await db.PendingScoreEvents.Where(item => item.GameId == game.GameId).ToListAsync();
        Assert.Equal(-8, pending.Where(item => item.UserId == game.Detective1Id).Sum(item => item.Delta));
        Assert.Equal(-8, pending.Where(item => item.UserId == game.Detective2Id).Sum(item => item.Delta));
        Assert.Equal(10, pending.Where(item => item.UserId == game.CriminalId).Sum(item => item.Delta));
        Assert.Equal(-5, pending.Where(item => item.UserId == game.Innocent1Id).Sum(item => item.Delta));
        Assert.Equal(0, await db.ScoreEntries.CountAsync(entry => entry.GameId == game.GameId));
        Assert.Contains(await db.OutboxMessages
            .Where(message => message.GameId == game.GameId && message.EventType == GameEvents.PublicActionAdded)
            .Select(message => message.PayloadJson)
            .ToListAsync(), payload => payload.Contains("\"action\":\"arrest\"", StringComparison.Ordinal));
    }

    [SqlServerFact]
    public async Task Two_concurrent_votes_produce_one_arrest_and_one_set_of_score_events()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 2);

        await using var firstScope = fixture.CreateScope();
        await using var secondScope = fixture.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IVoteService>();
        var second = secondScope.ServiceProvider.GetRequiredService<IVoteService>();

        var results = await Task.WhenAll(
            first.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id)),
            second.VoteAsync(game.GameId, game.Detective2Id!, Guid.NewGuid(), Vote(game.Innocent1Id)));

        Assert.All(results, response => Assert.Equal(200, response.StatusCode));
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Arrests.CountAsync(arrest => arrest.GameId == game.GameId));
        Assert.Equal(2, await db.AccusationVotes.CountAsync(vote => vote.GameId == game.GameId));
        Assert.Equal(4, await db.PendingScoreEvents.CountAsync(item => item.GameId == game.GameId));
        Assert.Equal((byte)1, (await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId)).AccusationsUsed);
    }

    [SqlServerFact]
    public async Task A_wrong_arrest_makes_the_innocent_a_spectator_and_keeps_the_game_open()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        var response = await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id));

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, response.Body.GetProperty("outcome").ValueKind);
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(GameStatus.Active, row.Status);
        Assert.Null(row.Outcome);
        Assert.True((await db.GamePlayers.SingleAsync(player =>
            player.GameId == game.GameId && player.UserId == game.Innocent1Id)).IsArrested);

        var states = check.ServiceProvider.GetRequiredService<IGameStateService>();
        var spectator = await states.GetAsync(game.GameId, game.Innocent1Id, false);
        Assert.IsType<SpectatorStateDto>(spectator);

        var statements = check.ServiceProvider.GetRequiredService<IStatementService>();
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            statements.SubmitAsync(
                game.GameId, game.Innocent1Id, Guid.NewGuid(),
                new StatementInput("I am only watching.", 1, "Statements", 1)));

        var detective = Assert.IsType<DetectiveViewDto>(await states.GetAsync(game.GameId, game.Detective1Id, false));
        Assert.NotNull(detective.MyVote);
        Assert.Equal(game.Innocent1Id, detective.MyVote.TargetUserId);
    }

    [SqlServerFact]
    public async Task Two_wrong_arrests_give_the_criminal_the_win_and_the_document_scores()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await using (var scope = fixture.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IVoteService>();
            await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id));
        }
        await CloseTrialAsync(fixture, game.GameId);

        await using (var move = fixture.CreateScope())
        {
            var db = move.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Games.SingleAsync(item => item.Id == game.GameId);
            row.Round = 2;
            row.Phase = Phase.Accusation;
            row.PhaseEndsAt = fixture.Clock.UtcNow.AddMinutes(5);
            row.StateVersion++;
            await db.SaveChangesAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IVoteService>();
            await service.VoteAsync(
                game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent2Id, 2));
        }
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var completed = await db2.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(GameStatus.Completed, completed.Status);
        Assert.Equal(Outcome.CriminalWin, completed.Outcome);
        Assert.False(completed.IsRunning);
        Assert.Equal((byte)2, completed.AccusationsUsed);
        Assert.Equal(RoomStatus.Lobby, (await db2.Rooms.SingleAsync(room => room.Id == game.RoomId)).Status);

        var entries = await db2.ScoreEntries.Where(entry => entry.GameId == game.GameId).ToListAsync();
        Assert.Equal(-21, entries.Where(entry => entry.UserId == game.Detective1Id).Sum(entry => entry.Delta));
        Assert.Equal(35, entries.Where(entry => entry.UserId == game.CriminalId).Sum(entry => entry.Delta));
        Assert.Contains(entries, entry => entry.EventKey == ScoreEventKeys.CriminalWin);
        Assert.Equal(1, await db2.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.GameCompleted));
    }

    [SqlServerFact]
    public async Task Catching_the_criminal_finalizes_a_detective_win()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IVoteService>();

        await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.CriminalId));
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var completed = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(GameStatus.Completed, completed.Status);
        Assert.Equal(Outcome.DetectivesWin, completed.Outcome);
        Assert.Equal((byte)1, completed.AccusationsUsed);

        var entries = await db.ScoreEntries.Where(entry => entry.GameId == game.GameId).ToListAsync();
        Assert.Equal(15, entries.Where(entry => entry.UserId == game.Detective1Id).Sum(entry => entry.Delta));
        Assert.Equal(-5, entries.Where(entry => entry.UserId == game.CriminalId).Sum(entry => entry.Delta));
        Assert.Equal(3, entries.Where(entry => entry.UserId == game.Innocent1Id).Sum(entry => entry.Delta));
        Assert.Equal(RoomStatus.Lobby, (await db.Rooms.SingleAsync(room => room.Id == game.RoomId)).Status);
    }

    [SqlServerFact]
    public async Task Round_three_without_a_catch_finalizes_a_criminal_win()
    {
        var game = await CreateGameAsync(
            fixture,
            round: 3,
            detectiveCount: 1,
            deadline: fixture.Clock.UtcNow.AddSeconds(-1));

        int processed;
        await using (var scope = fixture.CreateScope())
        {
            processed = await scope.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync();
        }

        Assert.Equal(1, processed);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var completed = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(GameStatus.Completed, completed.Status);
        Assert.Equal(Outcome.CriminalWin, completed.Outcome);
        var entries = await db.ScoreEntries.Where(entry => entry.GameId == game.GameId).ToListAsync();
        Assert.Equal(-5, entries.Where(entry => entry.UserId == game.Detective1Id).Sum(entry => entry.Delta));
        Assert.Equal(15, entries.Where(entry => entry.UserId == game.CriminalId).Sum(entry => entry.Delta));
        Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.GameCompleted));
    }

    [SqlServerFact]
    public async Task Cancellation_discards_pending_events_and_writes_no_scores_or_achievements()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await using (var scope = fixture.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IVoteService>();
            await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id));
        }

        CancellationResult result;
        await using (var scope = fixture.CreateScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<IGameCancellationService>()
                .CancelAsync(game.GameId, CancellationReasons.EssentialPlayerDeparted);
        }

        Assert.True(result.Cancelled);
        Assert.Equal(CancellationReasons.EssentialPlayerDeparted, result.Reason);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var cancelled = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(GameStatus.Cancelled, cancelled.Status);
        Assert.Equal(CancellationReasons.EssentialPlayerDeparted, cancelled.CancellationReason);
        Assert.NotNull(cancelled.CompletedAt);
        Assert.False(cancelled.IsRunning);
        Assert.Equal(0, await db.PendingScoreEvents.CountAsync(item => item.GameId == game.GameId));
        Assert.Equal(0, await db.ScoreEntries.CountAsync(entry => entry.GameId == game.GameId));
        Assert.Equal(0, await db.PlayerAchievements.CountAsync(item => item.GameId == game.GameId));
        Assert.Equal(RoomStatus.Lobby, (await db.Rooms.SingleAsync(room => room.Id == game.RoomId)).Status);
        Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.GameCancelled));

        var payload = await db.OutboxMessages
            .Where(message => message.GameId == game.GameId && message.EventType == GameEvents.GameCancelled)
            .Select(message => message.PayloadJson)
            .SingleAsync();
        Assert.DoesNotContain("hinge pin", payload, StringComparison.Ordinal);

        CancellationResult second;
        await using (var scope = fixture.CreateScope())
        {
            second = await scope.ServiceProvider.GetRequiredService<IGameCancellationService>()
                .CancelAsync(game.GameId, CancellationReasons.UnsafeRecovery);
        }

        Assert.False(second.Cancelled);

        var cancelledResult = Assert.IsType<CancelledResultDto>(
            await check.ServiceProvider.GetRequiredService<IResultService>()
                .GetAsync(game.GameId, game.Detective1Id));
        Assert.Equal(0, cancelledResult.ScoreEffect);
        Assert.Equal(CancellationReasons.EssentialPlayerDeparted, cancelledResult.CancellationReason);
        // A cancelled game never reveals who the criminal was.
        Assert.All(cancelledResult.Players, player =>
        {
            Assert.Equal(string.Empty, player.Role);
            Assert.Null(player.CharacterKey);
        });
    }

    [SqlServerFact]
    public async Task Racing_finalizations_write_one_set_of_score_entries()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PendingScoreEvents.AddRange(
                new PendingScoreEvent
                {
                    Id = Guid.NewGuid(), GameId = game.GameId, UserId = game.Detective1Id,
                    EventKey = ScoreEventKeys.CriminalWin, Delta = -5
                },
                new PendingScoreEvent
                {
                    Id = Guid.NewGuid(), GameId = game.GameId, UserId = game.CriminalId,
                    EventKey = ScoreEventKeys.CriminalWin, Delta = 15
                });
            await db.SaveChangesAsync();
        }

        await using var firstScope = fixture.CreateScope();
        await using var secondScope = fixture.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IFinalizationService>();
        var second = secondScope.ServiceProvider.GetRequiredService<IFinalizationService>();

        var results = await Task.WhenAll(
            first.FinalizeAsync(game.GameId, Outcome.CriminalWin),
            second.FinalizeAsync(game.GameId, Outcome.CriminalWin));

        Assert.All(results, response =>
        {
            Assert.Equal(200, response.StatusCode);
            Assert.Equal("CriminalWin", response.Body.GetProperty("outcome").GetString());
        });
        Assert.Equal(results[0].Body.GetRawText(), results[1].Body.GetRawText());

        await using var check = fixture.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db2.ScoreEntries.CountAsync(entry => entry.GameId == game.GameId));
        Assert.Equal(1, await db2.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.GameCompleted));
        Assert.Equal(RoomStatus.Lobby, (await db2.Rooms.SingleAsync(room => room.Id == game.RoomId)).Status);
    }

    [SqlServerFact]
    public async Task A_repeated_finalization_returns_the_stored_result_without_new_entries()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);

        await using (var first = fixture.CreateScope())
        {
            var response = await first.ServiceProvider.GetRequiredService<IFinalizationService>()
                .FinalizeAsync(game.GameId, Outcome.CriminalWin);
            Assert.Equal(200, response.StatusCode);
        }

        await using (var second = fixture.CreateScope())
        {
            var response = await second.ServiceProvider.GetRequiredService<IFinalizationService>()
                .FinalizeAsync(game.GameId, Outcome.CriminalWin);
            Assert.Equal(200, response.StatusCode);
            Assert.Equal("CriminalWin", response.Body.GetProperty("outcome").GetString());
        }

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.ScoreEntries.Where(entry => entry.GameId == game.GameId).ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.GameCompleted));
    }

    [SqlServerFact]
    public async Task The_result_is_available_only_to_members_of_a_terminal_game()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1, withCase: true);
        var outsider = NewUser("outsider", fixture.Clock.UtcNow);
        await using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(outsider);
            await db.SaveChangesAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var results = scope.ServiceProvider.GetRequiredService<IResultService>();

            var active = await Assert.ThrowsAsync<ConflictException>(() =>
                results.GetAsync(game.GameId, game.Detective1Id));
            Assert.Equal(DomainErrorCode.NotAvailable, active.Code);

            await Assert.ThrowsAsync<NotFoundException>(() =>
                results.GetAsync(game.GameId, outsider.Id));
        }

        await using (var scope = fixture.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IFinalizationService>()
                .FinalizeAsync(game.GameId, Outcome.CriminalWin);
        }

        await using (var check = fixture.CreateScope())
        {
            var results = check.ServiceProvider.GetRequiredService<IResultService>();
            var result = Assert.IsType<CompletedResultDto>(await results.GetAsync(game.GameId, game.Detective1Id));
            Assert.Contains("hinge pin", result.Solution, StringComparison.Ordinal);
            Assert.Equal("CriminalWin", result.Outcome);
            Assert.Equal(game.Detective1Id, result.MyUserId);
            Assert.Equal(5, result.Players.Count);
        }
    }

    [SqlServerFact]
    public async Task Actions_are_rejected_after_the_game_is_terminal()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await using (var scope = fixture.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IVoteService>();
            await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.CriminalId));
        }
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var votes = check.ServiceProvider.GetRequiredService<IVoteService>();
        var voteException = await Assert.ThrowsAsync<ConflictException>(() =>
            votes.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.Innocent1Id)));
        Assert.Equal(DomainErrorCode.PhaseChanged, voteException.Code);

        var statements = check.ServiceProvider.GetRequiredService<IStatementService>();
        var statementException = await Assert.ThrowsAsync<ConflictException>(() =>
            statements.SubmitAsync(
                game.GameId, game.Innocent1Id, Guid.NewGuid(),
                new StatementInput("Too late.", 1, "Statements", 1)));
        Assert.Equal(DomainErrorCode.PhaseChanged, statementException.Code);
    }

    [SqlServerFact]
    public async Task Achievements_are_awarded_once_for_a_completed_game_and_never_for_a_cancelled_one()
    {
        var game = await CreateGameAsync(fixture, detectiveCount: 1);
        await SeedAchievementDefinitionsAsync(fixture, game.SettingsVersionId);

        await using (var scope = fixture.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IVoteService>();
            await service.VoteAsync(game.GameId, game.Detective1Id, Guid.NewGuid(), Vote(game.CriminalId));
        }
        await CloseTrialAsync(fixture, game.GameId);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var awards = await db.PlayerAchievements
            .Where(achievement => achievement.GameId == game.GameId)
            .ToListAsync();
        Assert.Contains(awards, award => award.UserId == game.Detective1Id && award.AchievementCode == "first-case");
        Assert.Contains(awards, award => award.UserId == game.Detective1Id && award.AchievementCode == "first-detective-win");
        Assert.Contains(awards, award => award.UserId == game.CriminalId && award.AchievementCode == "first-case");
        Assert.DoesNotContain(awards, award => award.UserId == game.CriminalId && award.AchievementCode == "first-criminal-win");

        var completed = await db.Games
            .Include(item => item.Players)
            .AsNoTracking()
            .SingleAsync(item => item.Id == game.GameId);
        var awardedAgain = await check.ServiceProvider.GetRequiredService<IAchievementService>()
            .EvaluateAsync(completed, fixture.Clock.UtcNow);
        Assert.Equal(0, awardedAgain);
        Assert.Equal(awards.Count, await db.PlayerAchievements.CountAsync(achievement => achievement.GameId == game.GameId));

        var cancelledGame = await CreateGameAsync(fixture, detectiveCount: 1);
        await using (var cancelScope = fixture.CreateScope())
        {
            await cancelScope.ServiceProvider.GetRequiredService<IGameCancellationService>()
                .CancelAsync(cancelledGame.GameId, CancellationReasons.UnsafeRecovery);
        }

        await using var cancelledCheck = fixture.CreateScope();
        var cancelledDb = cancelledCheck.ServiceProvider.GetRequiredService<AppDbContext>();
        var cancelled = await cancelledDb.Games
            .Include(item => item.Players)
            .AsNoTracking()
            .SingleAsync(item => item.Id == cancelledGame.GameId);
        Assert.Equal(0, await cancelledCheck.ServiceProvider.GetRequiredService<IAchievementService>()
            .EvaluateAsync(cancelled, fixture.Clock.UtcNow));
        Assert.Equal(0, await cancelledDb.PlayerAchievements.CountAsync(achievement =>
            achievement.GameId == cancelledGame.GameId));
    }

    /// <summary>
    /// Runs the open trial to its verdict through the phase timer: discussion, then voting.
    /// With no ballots the tie keeps the detectives' call, so the accused is arrested.
    /// </summary>
    private static async Task CloseTrialAsync(SqlServerRepositoryFixture fixture, Guid gameId)
    {
        for (var step = 0; step < 2; step++)
        {
            await using var scope = fixture.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var trial = await db.AccusationTrials.AsNoTracking()
                .Where(item => item.GameId == gameId)
                .OrderByDescending(item => item.Round)
                .FirstOrDefaultAsync();
            if (trial is null || trial.Stage == TrialStage.Closed)
                return;
            var game = await db.Games.SingleAsync(item => item.Id == gameId);
            game.PhaseEndsAt = fixture.Clock.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync();
        }
    }

    private static VoteInput Vote(string targetUserId, byte round = 1) =>
        new(targetUserId, round, "Accusation", 1);

    private static async Task<TestGame> CreateGameAsync(
        SqlServerRepositoryFixture fixture,
        byte round = 1,
        Phase phase = Phase.Accusation,
        int detectiveCount = 2,
        byte accusationsUsed = 0,
        bool withCase = false,
        DateTime? deadline = null)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = fixture.Clock.UtcNow;

        var detective1 = NewUser("detective1", now);
        var detective2 = NewUser("detective2", now);
        var innocent1 = NewUser("innocent1", now);
        var innocent2 = NewUser("innocent2", now);
        var innocent3 = NewUser("innocent3", now);
        var criminal = NewUser("criminal", now);
        var settings = new SettingsVersion
        {
            Id = Guid.NewGuid(),
            VersionNo = Interlocked.Increment(ref _settingsVersion),
            ValuesJson = SettingsDefaults.Json,
            ChangedBy = detective1.Id,
            PublishedAt = now
        };
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = "a-" + Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Active,
            CreatedAt = now,
            StateVersion = 1
        };
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.Id,
            Number = 1,
            Status = GameStatus.Active,
            Round = round,
            Phase = phase,
            PhaseEndsAt = deadline ?? now.AddMinutes(5),
            AccusationsUsed = accusationsUsed,
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = 1,
            CreatedAt = now
        };

        db.Users.AddRange(detective1, detective2, innocent1, innocent2, innocent3, criminal);
        db.Rooms.Add(room);
        db.SettingsVersions.Add(settings);
        db.Games.Add(game);
        db.GamePlayers.Add(Player(game.Id, detective1.Id, GameRole.Detective, null));
        if (detectiveCount > 1)
            db.GamePlayers.Add(Player(game.Id, detective2.Id, GameRole.Detective, null));
        db.GamePlayers.Add(Player(game.Id, innocent1.Id, GameRole.Innocent, "curator"));
        db.GamePlayers.Add(Player(game.Id, innocent2.Id, GameRole.Innocent, "technician"));
        db.GamePlayers.Add(Player(game.Id, innocent3.Id, GameRole.Innocent, "guide"));
        db.GamePlayers.Add(Player(game.Id, criminal.Id, GameRole.Criminal, "archivist"));

        if (withCase)
        {
            db.GameCases.Add(new GameCase
            {
                GameId = game.Id,
                CaseVariantId = null,
                Source = CaseSource.AI,
                PayloadJson = CaseJson,
                SnapshotHash = new string('a', 64)
            });
        }

        await db.SaveChangesAsync();

        return new TestGame(
            game.Id,
            room.Id,
            settings.Id,
            detective1.Id,
            detectiveCount > 1 ? detective2.Id : null,
            innocent1.Id,
            innocent2.Id,
            innocent3.Id,
            criminal.Id);
    }

    private static GamePlayer Player(Guid gameId, string userId, GameRole role, string? characterKey) => new()
    {
        GameId = gameId,
        UserId = userId,
        Role = role,
        CharacterKey = characterKey,
        PrivateScript = "script",
        IsActive = true
    };

    private static async Task SeedAchievementDefinitionsAsync(SqlServerRepositoryFixture fixture, Guid settingsVersionId)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AchievementDefinitions.AddRange(
            Definition(settingsVersionId, "first-case", "First Case", "completedGames", 1),
            Definition(settingsVersionId, "first-detective-win", "First Detective Win", "detectiveWins", 1),
            Definition(settingsVersionId, "first-criminal-win", "First Criminal Win", "criminalWins", 1));
        await db.SaveChangesAsync();
    }

    private static AchievementDefinition Definition(
        Guid settingsVersionId, string code, string name, string metric, int minimum) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = name,
        CriteriaJson = SettingsValidator.SerializeCriteria(new AchievementCriteria(metric, minimum)),
        SettingsVersionId = settingsVersionId
    };

    private static AppUser NewUser(string name, DateTime now) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserName = name + "-" + Guid.NewGuid().ToString("N"),
        Email = name + "-" + Guid.NewGuid().ToString("N") + "@example.test",
        DisplayName = name,
        AvatarSeed = name,
        CreatedAt = now
    };

    private sealed record TestGame(
        Guid GameId,
        Guid RoomId,
        Guid SettingsVersionId,
        string Detective1Id,
        string? Detective2Id,
        string Innocent1Id,
        string Innocent2Id,
        string Innocent3Id,
        string CriminalId);
}
