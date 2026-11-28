using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Accepts one startup job per room. The room is locked, the ready roster is rechecked and
/// the game plus its durable generation job are created in the caller's transaction.
/// </summary>
internal sealed class StartService(
    AppDbContext database,
    GameCommandRunner runner,
    ICaseRepository cases,
    IOutboxWriter outbox,
    LobbyPresence presence) : IStartService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StartResult> StartAsync(
        Guid roomId, string hostUserId, Guid idempotencyKey, CancellationToken cancellationToken = default)
    {
        var request = GameCommandRequest.Create(
            hostUserId, idempotencyKey, "room-start", null, null, new { roomId });

        try
        {
            var response = await runner.ExecuteStartAsync(
                request,
                (savedGameId, token) => AuthorizeAsync(roomId, hostUserId, savedGameId, token),
                (now, token) => StartCoreAsync(roomId, hostUserId, now, token),
                cancellationToken);

            return ReadResult(response.Body);
        }
        catch (DuplicateException)
        {
            // Two different keys raced past the Lobby check. The filtered unique running-game
            // index kept exactly one game; return that game instead of creating a second job.
            var existing = await ExistingStartAsync(roomId, cancellationToken);
            if (existing is not null)
                return existing;

            throw;
        }
    }

    private async Task AuthorizeAsync(
        Guid roomId, string hostUserId, Guid? savedGameId, CancellationToken cancellationToken)
    {
        if (savedGameId is null)
            return;

        var game = await database.Games.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == savedGameId, cancellationToken);
        if (game is null || game.RoomId != roomId)
            throw new ForbiddenException();

        var isMember = await database.RoomMembers.AnyAsync(member =>
            member.RoomId == roomId && member.UserId == hostUserId && member.LeftAt == null, cancellationToken);
        if (!isMember)
            throw new ForbiddenException();
    }

    private async Task<GameStartChange> StartCoreAsync(
        Guid roomId, string hostUserId, DateTime now, CancellationToken cancellationToken)
    {
        var room = await database.Rooms
            .FromSql($"SELECT * FROM [dbo].[Rooms] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {roomId}")
            .Include(candidate => candidate.Members)
            .SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException();

        if (room.Status != RoomStatus.Lobby)
        {
            var existing = await ExistingStartAsync(roomId, cancellationToken);
            if (existing is not null)
                return new GameStartChange(existing.GameId, Response(existing));

            throw new ConflictException(DomainErrorCode.RoomNotOpen);
        }

        if (!string.Equals(room.HostUserId, hostUserId, StringComparison.Ordinal))
            throw new ForbiddenException();

        var members = room.Members.Where(member => member.LeftAt is null).ToArray();
        if (members.Length is < GameRules.MinimumPlayers or > GameRules.MaximumPlayers
            || members.Any(member => !member.IsReady)
            || members.Any(member => !presence.IsConnected(room.Id, member.UserId)))
        {
            throw new ConflictException(DomainErrorCode.RoomNotOpen);
        }

        if (await cases.CountCompletePublishedFamiliesAsync(cancellationToken) < 5)
            throw new LibraryNotReadyException();

        var settings = await database.SettingsVersions.AsNoTracking()
            .OrderByDescending(version => version.VersionNo)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ValidationException("Game settings are not configured.");

        var number = await database.Games
            .Where(game => game.RoomId == roomId)
            .MaxAsync(game => (int?)game.Number, cancellationToken) ?? 0;
        number = checked(number + 1);

        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.Id,
            Number = number,
            Status = GameStatus.Starting,
            Round = 1,
            Phase = Phase.Briefing,
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = 1,
            CreatedAt = now
        };

        var job = new GenerationJob
        {
            Id = Guid.NewGuid(),
            GameId = game.Id,
            RequestId = Guid.NewGuid(),
            Status = JobStatus.Pending,
            DeadlineAt = now.Add(GenerationBudget.AiBudget),
            Attempts = 0,
            AiWaitMs = 0,
            LocalLoadMs = 0
        };

        room.Status = RoomStatus.Starting;
        room.StateVersion++;

        database.Games.Add(game);
        database.GenerationJobs.Add(job);
        outbox.AddRoom(room.Id, room.StateVersion, "RoomStarting", JsonSerializer.Serialize(new
        {
            roomId = room.Id,
            gameId = game.Id,
            jobId = job.Id,
            stateVersion = room.StateVersion
        }));

        return new GameStartChange(game.Id, new GameCommandResponse(
            StatusCodes.Status202Accepted,
            JsonSerializer.SerializeToElement(new { gameId = game.Id, jobId = job.Id, status = "Starting" })));
    }

    private async Task<StartResult?> ExistingStartAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var game = await database.Games.AsNoTracking()
            .Where(candidate => candidate.RoomId == roomId && candidate.IsRunning)
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (game is null)
            return null;

        var job = await database.GenerationJobs.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.GameId == game.Id, cancellationToken);
        if (job is null)
            return null;

        return new StartResult(game.Id, job.Id, game.Status == GameStatus.Active ? "Active" : "Starting");
    }

    private static GameCommandResponse Response(StartResult result) => new(
        StatusCodes.Status202Accepted,
        JsonSerializer.SerializeToElement(new
        {
            gameId = result.GameId,
            jobId = result.JobId,
            status = result.Status
        }));

    private static StartResult ReadResult(JsonElement body) =>
        JsonSerializer.Deserialize<StartResult>(body, JsonOptions)
        ?? throw new InvalidOperationException("The stored start response is invalid.");
}
