using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

public sealed class GameplaySqlTests(SqlServerRepositoryFixture fixture)
    : IClassFixture<SqlServerRepositoryFixture>
{
    private static int _settingsVersion;

    [SqlServerFact]
    public async Task Statement_is_saved_once_replays_its_receipt_and_rejects_a_duplicate()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Statements);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStatementService>();
        var key = Guid.NewGuid();
        var input = new StatementInput("I saw the curator near the case.", 1, "Statements", 1);

        var first = await service.SubmitAsync(game.GameId, game.SuspectId, key, input);
        Assert.Equal(201, first.StatusCode);

        var replay = await service.SubmitAsync(game.GameId, game.SuspectId, key, input);
        Assert.Equal(201, replay.StatusCode);
        Assert.Equal(first.Body.GetRawText(), replay.Body.GetRawText());

        var duplicate = await Assert.ThrowsAsync<ConflictException>(() =>
            service.SubmitAsync(game.GameId, game.SuspectId, Guid.NewGuid(), input));
        Assert.Equal(DomainErrorCode.Duplicate, duplicate.Code);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Statements.CountAsync(statement => statement.GameId == game.GameId));
        Assert.Equal(1, await db.ActionReceipts.CountAsync(receipt => receipt.GameId == game.GameId));
        Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.PublicActionAdded));
    }

    [SqlServerFact]
    public async Task Two_different_players_can_submit_statements_in_the_same_phase()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Statements);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStatementService>();

        var first = await service.SubmitAsync(
            game.GameId, game.SuspectId, Guid.NewGuid(),
            new StatementInput("I saw the curator near the case.", 1, "Statements", 1));
        Assert.Equal(201, first.StatusCode);

        // The second player sends the version they observed before the first statement.
        // The guard accepts it because the round and phase still match.
        var second = await service.SubmitAsync(
            game.GameId, game.CriminalId, Guid.NewGuid(),
            new StatementInput("I was in the archive.", 1, "Statements", 1));
        Assert.Equal(201, second.StatusCode);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.Statements.CountAsync(statement => statement.GameId == game.GameId));
        Assert.Equal(3L, (await db.Games.SingleAsync(item => item.Id == game.GameId)).StateVersion);
    }

    [SqlServerFact]
    public async Task A_detective_can_ask_two_questions_and_the_server_assigns_slots()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Questioning);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IQuestionService>();

        var first = await service.AskAsync(
            game.GameId, game.DetectiveId, Guid.NewGuid(),
            new QuestionInput(game.SuspectId, "Where were you?", 1, "Questioning", 1));
        Assert.Equal(201, first.StatusCode);
        Assert.Equal((byte)1, first.Body.GetProperty("slot").GetByte());

        var second = await service.AskAsync(
            game.GameId, game.DetectiveId, Guid.NewGuid(),
            new QuestionInput(game.CriminalId, "Why did you leave early?", 1, "Questioning", 2));
        Assert.Equal(201, second.StatusCode);
        Assert.Equal((byte)2, second.Body.GetProperty("slot").GetByte());

        var third = await Assert.ThrowsAsync<ConflictException>(() =>
            service.AskAsync(
                game.GameId, game.DetectiveId, Guid.NewGuid(),
                new QuestionInput(game.SuspectId, "A third question?", 1, "Questioning", 3)));
        Assert.Equal(DomainErrorCode.Duplicate, third.Code);

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var questions = await db.Questions
            .Where(question => question.GameId == game.GameId)
            .OrderBy(question => question.Slot)
            .ToListAsync();
        Assert.Equal(new byte[] { 1, 2 }, questions.Select(question => question.Slot).ToArray());
    }

    [SqlServerFact]
    public async Task An_oversized_or_empty_statement_is_rejected()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Statements);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStatementService>();

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.SubmitAsync(
                game.GameId, game.SuspectId, Guid.NewGuid(),
                new StatementInput(new string('x', 1001), 1, "Statements", 1)));

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.SubmitAsync(
                game.GameId, game.SuspectId, Guid.NewGuid(),
                new StatementInput("   ", 1, "Statements", 1)));
    }

    [SqlServerFact]
    public async Task A_spectator_cannot_submit_a_statement()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Statements);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStatementService>();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.SubmitAsync(
                game.GameId, game.SpectatorId, Guid.NewGuid(),
                new StatementInput("I am only watching.", 1, "Statements", 1)));
    }

    [SqlServerFact]
    public async Task A_question_cannot_target_a_detective_or_an_arrested_player()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Questioning);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IQuestionService>();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.AskAsync(
                game.GameId, game.DetectiveId, Guid.NewGuid(),
                new QuestionInput(game.DetectiveId, "Why are you a detective?", 1, "Questioning", 1)));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.AskAsync(
                game.GameId, game.DetectiveId, Guid.NewGuid(),
                new QuestionInput(game.SpectatorId, "Why were you arrested?", 1, "Questioning", 1)));

        await using (var seed = fixture.CreateScope())
        {
            var seedDb = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            var departed = await seedDb.GamePlayers.SingleAsync(player =>
                player.GameId == game.GameId && player.UserId == game.CriminalId);
            departed.DepartedAt = fixture.Clock.UtcNow;
            await seedDb.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.AskAsync(
                game.GameId, game.DetectiveId, Guid.NewGuid(),
                new QuestionInput(game.CriminalId, "Why did you leave?", 1, "Questioning", 1)));

        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.Questions.CountAsync(question => question.GameId == game.GameId));
    }

    [SqlServerFact]
    public async Task Only_the_named_target_can_answer_once()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Questioning);
        var questionId = Guid.NewGuid();
        await using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Questions.Add(new Question
            {
                Id = questionId,
                GameId = game.GameId,
                Round = 1,
                DetectiveId = game.DetectiveId,
                Slot = 1,
                TargetId = game.SuspectId,
                Text = "Where were you?",
                AskedAt = fixture.Clock.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IAnswerService>();
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.AnswerAsync(
                game.GameId, game.CriminalId, questionId, Guid.NewGuid(),
                new AnswerInput("Not my question.", 1, "Questioning", 1)));

        var first = await service.AnswerAsync(
            game.GameId, game.SuspectId, questionId, Guid.NewGuid(),
            new AnswerInput("I was in the gallery.", 1, "Questioning", 1));
        Assert.Equal(200, first.StatusCode);

        var second = await Assert.ThrowsAsync<ConflictException>(() =>
            service.AnswerAsync(
                game.GameId, game.SuspectId, questionId, Guid.NewGuid(),
                new AnswerInput("Again.", 1, "Questioning", 2)));
        Assert.Equal(DomainErrorCode.Duplicate, second.Code);
    }

    [SqlServerFact]
    public async Task A_late_answer_is_rejected()
    {
        var game = await CreateGameAsync(
            fixture, phase: Phase.Questioning, deadline: fixture.Clock.UtcNow.AddSeconds(-1));
        var questionId = Guid.NewGuid();
        await using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Questions.Add(new Question
            {
                Id = questionId,
                GameId = game.GameId,
                Round = 1,
                DetectiveId = game.DetectiveId,
                Slot = 1,
                TargetId = game.SuspectId,
                Text = "Where were you?",
                AskedAt = fixture.Clock.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IAnswerService>();

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            service.AnswerAsync(
                game.GameId, game.SuspectId, questionId, Guid.NewGuid(),
                new AnswerInput("Too late.", 1, "Questioning", 1)));
        Assert.Equal(DomainErrorCode.PhaseChanged, exception.Code);
    }

    [SqlServerFact]
    public async Task A_late_statement_is_rejected_without_a_state_change()
    {
        var game = await CreateGameAsync(
            fixture, phase: Phase.Statements, deadline: fixture.Clock.UtcNow.AddSeconds(-1));
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStatementService>();

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            service.SubmitAsync(
                game.GameId, game.SuspectId, Guid.NewGuid(),
                new StatementInput("Too late.", 1, "Statements", 1)));

        Assert.Equal(DomainErrorCode.PhaseChanged, exception.Code);
        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1L, (await db.Games.SingleAsync(item => item.Id == game.GameId)).StateVersion);
        Assert.Equal(0, await db.Statements.CountAsync(statement => statement.GameId == game.GameId));
    }

    [SqlServerFact]
    public async Task A_detective_cannot_submit_a_statement()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.Statements);
        await using var scope = fixture.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStatementService>();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.SubmitAsync(
                game.GameId, game.DetectiveId, Guid.NewGuid(),
                new StatementInput("I am the detective.", 1, "Statements", 1)));
    }

    [SqlServerFact]
    public async Task Clue_release_publishes_public_and_private_clues_once()
    {
        var game = await CreateGameAsync(fixture, phase: Phase.ClueRelease);
        var now = fixture.Clock.UtcNow;
        var publicClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.GameId, ClueKey = "public-1", Round = 1,
            Audience = ClueAudience.Public, Body = "Public clue", ReleasedAt = null
        };
        var detectiveClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.GameId, ClueKey = "detective-1", Round = 1,
            Audience = ClueAudience.Detectives, Body = "Detective clue", ReleasedAt = null
        };
        var characterClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.GameId, ClueKey = "curator-1", Round = 1,
            Audience = ClueAudience.Character, CharacterKey = "curator", Body = "Curator clue", ReleasedAt = null
        };
        var futureClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.GameId, ClueKey = "future-1", Round = 2,
            Audience = ClueAudience.Public, Body = "Future clue", ReleasedAt = null
        };

        await using (var seed = fixture.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.GameClues.AddRange(publicClue, detectiveClue, characterClue, futureClue);
            await db.SaveChangesAsync();
        }

        await using (var scope = fixture.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IClueReleaseService>();
            var gameRow = new Game { Id = game.GameId, Round = 1 };
            var released = await service.ReleaseCurrentRoundAsync(gameRow, 1, now);
            Assert.Equal(3, released);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }

        await using (var check = fixture.CreateScope())
        {
            var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.NotNull((await db.GameClues.SingleAsync(clue => clue.Id == publicClue.Id)).ReleasedAt);
            Assert.NotNull((await db.GameClues.SingleAsync(clue => clue.Id == detectiveClue.Id)).ReleasedAt);
            Assert.NotNull((await db.GameClues.SingleAsync(clue => clue.Id == characterClue.Id)).ReleasedAt);
            Assert.Null((await db.GameClues.SingleAsync(clue => clue.Id == futureClue.Id)).ReleasedAt);
            Assert.Equal(1, await db.ClueRecipients.CountAsync(recipient =>
                recipient.GameId == game.GameId && recipient.UserId == game.DetectiveId));
            Assert.Equal(1, await db.ClueRecipients.CountAsync(recipient =>
                recipient.GameId == game.GameId && recipient.UserId == game.SuspectId));
            Assert.Equal(0, await db.ClueRecipients.CountAsync(recipient =>
                recipient.GameId == game.GameId && recipient.UserId == game.SpectatorId));
            Assert.Equal(3, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.ClueReleased));
        }

        await using (var repeat = fixture.CreateScope())
        {
            var service = repeat.ServiceProvider.GetRequiredService<IClueReleaseService>();
            var gameRow = new Game { Id = game.GameId, Round = 1 };
            Assert.Equal(0, await service.ReleaseCurrentRoundAsync(gameRow, 2, now.AddSeconds(1)));
        }
    }

    [SqlServerFact]
    public async Task Phase_timer_advances_once_and_skips_paused_games()
    {
        var game = await CreateGameAsync(
            fixture, round: 1, phase: Phase.Briefing,
            deadline: fixture.Clock.UtcNow.AddSeconds(-1), version: 1);
        var paused = await CreateGameAsync(
            fixture, round: 1, phase: Phase.Briefing,
            deadline: fixture.Clock.UtcNow.AddSeconds(-1), version: 1, paused: true);

        int processed;
        await using (var scope = fixture.CreateScope())
        {
            processed = await scope.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync();
        }

        Assert.Equal(1, processed);
        await using (var check = fixture.CreateScope())
        {
            var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
            var advanced = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
            Assert.Equal(Phase.Statements, advanced.Phase);
            Assert.Equal(2L, advanced.StateVersion);
            Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
                message.GameId == game.GameId && message.EventType == GameEvents.PhaseChanged));

            var untouched = await db.Games.AsNoTracking().SingleAsync(item => item.Id == paused.GameId);
            Assert.Equal(Phase.Briefing, untouched.Phase);
            Assert.Equal(1L, untouched.StateVersion);
        }

        await using (var scope = fixture.CreateScope())
        {
            var runner = scope.ServiceProvider.GetRequiredService<LastClue.Application.Commands.GameCommandRunner>();
            var stale = await Assert.ThrowsAsync<ConflictException>(() =>
                runner.ExecuteSystemAsync(
                    game.GameId, 1, "stale-timer",
                    (_, _, _, _) => throw new InvalidOperationException("A stale timer must not apply."),
                    CancellationToken.None));
            Assert.Equal(DomainErrorCode.PhaseChanged, stale.Code);
        }
    }

    [SqlServerFact]
    public async Task Two_timer_firings_advance_only_once()
    {
        var game = await CreateGameAsync(
            fixture, round: 1, phase: Phase.Briefing,
            deadline: fixture.Clock.UtcNow.AddSeconds(-1), version: 1);

        await using var first = fixture.CreateScope();
        await using var second = fixture.CreateScope();
        var results = await Task.WhenAll(
            first.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync(),
            second.ServiceProvider.GetRequiredService<IPhaseTimerProcessor>().ProcessDueAsync());

        // Other tests share this database and may leave due games, so only require at least this one.
        Assert.True(results.Sum() >= 1);
        await using var check = fixture.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var advanced = await db.Games.AsNoTracking().SingleAsync(item => item.Id == game.GameId);
        Assert.Equal(Phase.Statements, advanced.Phase);
        Assert.Equal(2L, advanced.StateVersion);
        Assert.Equal(1, await db.OutboxMessages.CountAsync(message =>
            message.GameId == game.GameId && message.EventType == GameEvents.PhaseChanged));
    }

    private static async Task<TestGame> CreateGameAsync(
        SqlServerRepositoryFixture fixture,
        byte round = 1,
        Phase phase = Phase.Statements,
        long version = 1,
        DateTime? deadline = null,
        bool paused = false)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = fixture.Clock.UtcNow;

        var users = new[]
        {
            NewUser("detective", now),
            NewUser("suspect", now),
            NewUser("criminal", now),
            NewUser("spectator", now)
        };
        var settings = new SettingsVersion
        {
            Id = Guid.NewGuid(),
            VersionNo = Interlocked.Increment(ref _settingsVersion),
            ValuesJson = SettingsDefaults.Json,
            ChangedBy = users[0].Id,
            PublishedAt = now
        };
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = "p-" + Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Active,
            CreatedAt = now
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
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = version,
            CreatedAt = now,
            PauseStartedAt = paused ? now.AddSeconds(-1) : null
        };

        db.Users.AddRange(users);
        db.Rooms.Add(room);
        db.SettingsVersions.Add(settings);
        db.Games.Add(game);
        db.GamePlayers.Add(new GamePlayer
        {
            GameId = game.Id, UserId = users[0].Id, Role = GameRole.Detective, IsActive = true
        });
        db.GamePlayers.Add(new GamePlayer
        {
            GameId = game.Id, UserId = users[1].Id, Role = GameRole.Innocent,
            CharacterKey = "curator", IsActive = true
        });
        db.GamePlayers.Add(new GamePlayer
        {
            GameId = game.Id, UserId = users[2].Id, Role = GameRole.Criminal,
            CharacterKey = "archivist", IsActive = true
        });
        db.GamePlayers.Add(new GamePlayer
        {
            GameId = game.Id, UserId = users[3].Id, Role = GameRole.Innocent,
            CharacterKey = "technician", IsActive = true, IsArrested = true
        });
        await db.SaveChangesAsync();

        return new TestGame(game.Id, users[0].Id, users[1].Id, users[2].Id, users[3].Id);
    }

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
        string DetectiveId,
        string SuspectId,
        string CriminalId,
        string SpectatorId);
}
