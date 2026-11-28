using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Application.Rooms;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Commits the immutable case snapshot, the role assignment, the clue schedule and the first
/// phase in one transaction. If the locked roster is no longer intact, the same transaction
/// cancels the startup and returns the room to the lobby without scores.
/// </summary>
internal sealed class ActivationService(
    AppDbContext database,
    IUnitOfWork unitOfWork,
    ICaseRepository cases,
    IOutboxWriter outbox,
    LobbyPresence presence,
    IRandom random,
    TimeProvider clock) : IActivationService
{
    public async Task<ActivationResult> ActivateAsync(
        Guid jobId, string leaseOwner, CaseSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var job = await database.GenerationJobs
                .FromSql($"SELECT * FROM [GenerationJobs] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {jobId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (job is null || !OwnsLease(job, leaseOwner, now) || job.Status != JobStatus.Running)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return new ActivationResult(ActivationStatus.Stale);
            }

            var game = await database.Games
                .FromSql($"SELECT * FROM [Games] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {job.GameId}")
                .Include(candidate => candidate.Players)
                .SingleOrDefaultAsync(cancellationToken);

            if (game is null || game.Status != GameStatus.Starting)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return new ActivationResult(ActivationStatus.Stale);
            }

            var room = await database.Rooms
                .FromSql($"SELECT * FROM [Rooms] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {game.RoomId}")
                .Include(candidate => candidate.Members)
                .SingleOrDefaultAsync(cancellationToken);

            if (room is null)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return new ActivationResult(ActivationStatus.Stale);
            }

            var members = room.Members.Where(member => member.LeftAt is null).ToArray();
            var rosterIntact = members.Length == snapshot.Payload.PlayerCount
                && members.All(member => presence.IsConnected(room.Id, member.UserId));

            if (!rosterIntact)
            {
                return await CancelCoreAsync(
                    job, game, room, now,
                    "The roster changed or a member disconnected during startup.",
                    cancellationToken);
            }

            var assignments = RoleAssigner.Assign(
                members.Select(member => member.UserId).ToArray(), snapshot.Payload, random);

            foreach (var assignment in assignments)
            {
                database.GamePlayers.Add(new GamePlayer
                {
                    GameId = game.Id,
                    UserId = assignment.UserId,
                    Role = assignment.Role,
                    CharacterKey = assignment.CharacterKey,
                    PrivateScript = assignment.PrivateScript,
                    IsActive = true
                });
            }

            cases.AddGameCase(new GameCase
            {
                GameId = game.Id,
                CaseVariantId = snapshot.CaseVariantId,
                Source = snapshot.Source,
                PayloadJson = snapshot.PayloadJson,
                SnapshotHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.PayloadJson)))
                    .ToLowerInvariant()
            });

            foreach (var clue in snapshot.Payload.Clues)
            {
                database.GameClues.Add(new GameClue
                {
                    Id = Guid.NewGuid(),
                    GameId = game.Id,
                    ClueKey = clue.Key,
                    Round = (byte)clue.Round,
                    Audience = Enum.Parse<ClueAudience>(clue.Audience),
                    CharacterKey = clue.CharacterKey,
                    Body = clue.Body,
                    ReleasedAt = null
                });
            }

            var settings = SettingsValidator.Parse(game.SettingsJson);
            game.Status = GameStatus.Active;
            game.Round = 1;
            game.Phase = Phase.Briefing;
            game.PhaseEndsAt = now.AddSeconds(settings.PhaseSeconds.Briefing);
            game.StateVersion++;

            room.Status = RoomStatus.Active;
            room.StateVersion++;

            job.Status = JobStatus.Succeeded;
            job.LeaseUntil = null;
            job.LeaseOwner = null;

            outbox.AddGame(game.Id, game.StateVersion, "GameStarted", JsonSerializer.Serialize(new
            {
                gameId = game.Id,
                round = game.Round,
                phase = game.Phase.ToString(),
                deadline = game.PhaseEndsAt,
                stateVersion = game.StateVersion
            }));

            outbox.AddRoom(room.Id, room.StateVersion, "GameStarted", JsonSerializer.Serialize(new
            {
                roomId = room.Id,
                gameId = game.Id,
                stateVersion = room.StateVersion
            }));

            foreach (var assignment in assignments)
            {
                outbox.AddPrivate(game.Id, assignment.UserId, game.StateVersion, "PrivateViewChanged",
                    JsonSerializer.Serialize(new
                    {
                        gameId = game.Id,
                        stateVersion = game.StateVersion,
                        reason = "started"
                    }));
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new ActivationResult(ActivationStatus.Activated, game.Id);
        }
        catch
        {
            if (database.Database.CurrentTransaction is not null)
                await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<ActivationResult> CancelAsync(
        Guid jobId, string leaseOwner, string reason, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var job = await database.GenerationJobs
                .FromSql($"SELECT * FROM [GenerationJobs] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {jobId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (job is null || !OwnsLease(job, leaseOwner, now) || job.Status != JobStatus.Running)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return new ActivationResult(ActivationStatus.Stale);
            }

            var game = await database.Games
                .FromSql($"SELECT * FROM [Games] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {job.GameId}")
                .SingleOrDefaultAsync(cancellationToken);

            var room = game is null
                ? null
                : await database.Rooms
                    .FromSql($"SELECT * FROM [Rooms] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {game.RoomId}")
                    .Include(candidate => candidate.Members)
                    .SingleOrDefaultAsync(cancellationToken);

            if (game is null || room is null)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return new ActivationResult(ActivationStatus.Stale);
            }

            return await CancelCoreAsync(job, game, room, now, reason, cancellationToken);
        }
        catch
        {
            if (database.Database.CurrentTransaction is not null)
                await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<ActivationResult> CancelCoreAsync(
        GenerationJob job, Game game, Room room, DateTime now, string reason, CancellationToken cancellationToken)
    {
        job.Status = JobStatus.Failed;
        job.LastErrorCode = Truncate(reason, 40);
        job.LeaseUntil = null;
        job.LeaseOwner = null;

        game.Status = GameStatus.Cancelled;
        game.CompletedAt = now;
        game.CancellationReason = Truncate(reason, 200);
        game.Outcome = null;
        game.StateVersion++;

        room.Status = RoomStatus.Lobby;
        room.StateVersion++;
        foreach (var member in room.Members.Where(member => member.LeftAt is null))
            member.IsReady = false;

        outbox.AddRoom(room.Id, room.StateVersion, "StartupFailed", JsonSerializer.Serialize(new
        {
            roomId = room.Id,
            gameId = game.Id,
            reason = "The case could not be loaded. The room is back in the lobby.",
            stateVersion = room.StateVersion
        }));

        outbox.AddGame(game.Id, game.StateVersion, "GameCancelled", JsonSerializer.Serialize(new
        {
            gameId = game.Id,
            reason = "Startup cancelled.",
            stateVersion = game.StateVersion
        }));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);
        return new ActivationResult(ActivationStatus.Cancelled, game.Id, reason);
    }

    private static bool OwnsLease(GenerationJob job, string leaseOwner, DateTime now) =>
        string.Equals(job.LeaseOwner, leaseOwner, StringComparison.Ordinal)
        && job.LeaseUntil is { } leaseUntil && leaseUntil > now;

    private static string Truncate(string value, int maximum) =>
        value.Length <= maximum ? value : value[..maximum];
}
