using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Applies the single terminal transaction. The game lock is held by the caller, so a repeated or
/// concurrent finalization either sees a completed game and returns its stored result, or waits for
/// the first writer and then returns the same result. Score rows are copied once, achievements are
/// evaluated once, and the room returns to the lobby in the same transaction.
/// </summary>
internal sealed class FinalizationService(
    AppDbContext database,
    IUnitOfWork unitOfWork,
    IAchievementService achievements,
    GameRoomCompletion rooms,
    IGameRepository games,
    IClock clock,
    Progress.XpService xp) : IFinalizationService
{
    private const int MaxRetries = 2;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<FinalizationChange> ApplyAsync(
        Game game,
        Outcome outcome,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (game.Status == GameStatus.Completed)
        {
            if (game.Outcome != outcome)
                throw new ConflictException(DomainErrorCode.ConcurrencyConflict);
            return new FinalizationChange(BuildResponse(game, game.Outcome ?? outcome, game.StateVersion), []);
        }

        if (game.Status != GameStatus.Active)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

        game.Outcome = outcome;
        game.Status = GameStatus.Completed;
        // SQL keeps milliseconds; store the same value the response returns.
        game.CompletedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        game.PhaseEndsAt = null;
        game.PauseStartedAt = null;

        var settings = SettingsValidator.Parse(game.SettingsJson);
        var pending = await database.PendingScoreEvents.AsNoTracking()
            .Where(scoreEvent => scoreEvent.GameId == game.Id)
            .ToListAsync(cancellationToken);

        // A finalization may run inside a vote or timer command whose score events are staged in
        // the change tracker and are therefore not visible to the query above.
        pending.AddRange(database.PendingScoreEvents.Local.Where(scoreEvent => scoreEvent.GameId == game.Id));

        if (outcome == Outcome.CriminalWin && pending.All(scoreEvent => scoreEvent.EventKey != ScoreEventKeys.CriminalWin))
        {
            var criminalWin = ScoreEngine.Calculate(
                game.Id,
                game.Players.ToArray(),
                new ScoreEvent(ScoreEventKind.CriminalWins, game.Round),
                settings);
            database.PendingScoreEvents.AddRange(criminalWin);
            pending.AddRange(criminalWin);
        }

        if (outcome == Outcome.DetectivesWin)
        {
            var catchKey = ScoreEventKeys.For(ScoreEventKind.CriminalArrested, game.Round);
            var hasCatch = game.Arrests.Any(arrest => arrest.Round == game.Round && arrest.IsCriminal);
            if (hasCatch && pending.All(scoreEvent => scoreEvent.EventKey != catchKey))
            {
                var catchEvents = ScoreEngine.Calculate(
                    game.Id,
                    game.Players.ToArray(),
                    new ScoreEvent(ScoreEventKind.CriminalArrested, game.Round),
                    settings);
                database.PendingScoreEvents.AddRange(catchEvents);
                pending.AddRange(catchEvents);
            }
        }

        var existingEntries = await database.ScoreEntries.AsNoTracking()
            .Where(entry => entry.GameId == game.Id)
            .ToListAsync(cancellationToken);
        var existingKeys = existingEntries
            .Select(entry => (entry.UserId, entry.EventKey))
            .ToHashSet();

        var newEntries = new List<ScoreEntry>();
        foreach (var scoreEvent in pending)
        {
            if (!existingKeys.Add((scoreEvent.UserId, scoreEvent.EventKey)))
                continue;

            newEntries.Add(new ScoreEntry
            {
                Id = Guid.NewGuid(),
                GameId = game.Id,
                UserId = scoreEvent.UserId,
                EventKey = scoreEvent.EventKey,
                Delta = scoreEvent.Delta,
                CompletedAt = now
            });
        }

        database.ScoreEntries.AddRange(newEntries);
        await rooms.ReturnToLobbyAsync(game.RoomId, cancellationToken);

        // Flush the terminal state and the ledger so achievement evaluation can see this game as
        // completed in the same transaction.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await achievements.EvaluateAsync(game, now, cancellationToken);
        await xp.AwardAsync(game, now, cancellationToken);

        var completedEvent = new OutboxMessage
        {
            Audience = OutboxAudience.Public,
            EventType = GameEvents.GameCompleted,
            PayloadJson = JsonSerializer.Serialize(new
            {
                gameId = game.Id,
                outcome = outcome.ToString(),
                completedAt = now,
                stateVersion = nextVersion
            }, JsonOptions)
        };

        return new FinalizationChange(BuildResponse(game, outcome, nextVersion), [completedEvent]);
    }

    public async Task<GameCommandResponse> FinalizeAsync(
        Guid gameId,
        Outcome outcome,
        CancellationToken cancellationToken = default)
    {
        if (gameId == Guid.Empty)
            throw new ArgumentException("A finalization requires a game ID.", nameof(gameId));

        for (var attempt = 0; ; attempt++)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
                var game = await games.GetGameForUpdateAsync(gameId, cancellationToken)
                    ?? throw new NotFoundException();

                if (game.Status == GameStatus.Completed)
                {
                    if (game.Outcome != outcome)
                        throw new ConflictException(DomainErrorCode.ConcurrencyConflict);
                    var stored = BuildResponse(game, game.Outcome ?? outcome, game.StateVersion);
                    await unitOfWork.CommitAsync(cancellationToken);
                    return stored;
                }

                if (game.Status != GameStatus.Active)
                    throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

                var now = clock.UtcNow;
                var nextVersion = checked(game.StateVersion + 1);
                var change = await ApplyAsync(game, outcome, now, nextVersion, cancellationToken);
                game.StateVersion = nextVersion;

                foreach (var message in change.Events)
                {
                    message.RoomId = null;
                    message.GameId = game.Id;
                    message.StateVersion = nextVersion;
                    message.CreatedAt = now;
                    games.AddOutboxMessage(message);
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                return change.Response;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxRetries)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                throw;
            }
        }
    }

    private static GameCommandResponse BuildResponse(Game game, Outcome outcome, long stateVersion) =>
        new(StatusCodes.Status200OK,
            JsonSerializer.SerializeToElement(
                new FinalizationResultDto(
                    game.Id,
                    GameStatus.Completed.ToString(),
                    outcome.ToString(),
                    DateTime.SpecifyKind(game.CompletedAt ?? DateTime.UnixEpoch, DateTimeKind.Utc),
                    stateVersion),
                JsonOptions));
}
