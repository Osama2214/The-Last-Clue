using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Startup recovery. It reloads unfinished jobs and games before any worker starts, reclaims
/// only expired leases, closes stale presence, applies the reconnect rules, and lets the phase
/// timer advance at most once under its version guard. It never reassigns roles, repeats a
/// clue release or awards scores twice; unsafe state is cancelled without points.
/// </summary>
internal sealed class RecoveryService(
    IUnitOfWork unitOfWork,
    IGameRepository games,
    IGameCancellationService cancellation,
    IGamePresenceService presence,
    IPhaseTimerProcessor timer,
    AppDbContext database,
    IClock clock,
    ILogger<RecoveryService> logger) : IRecoveryService
{
    public async Task<RecoveryReport> RecoverAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var jobsRequeued = await RequeueExpiredLeasesAsync(now, cancellationToken);
        var unsent = await database.OutboxMessages
            .CountAsync(message => message.DispatchedAt == null, cancellationToken);

        // Every in-memory connection died with the previous process. Close the stored rows once
        // for all games, including terminal ones, so they cannot shadow a later reconnect.
        await database.PlayerConnections
            .Where(connection => connection.ClosedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(connection => connection.ClosedAt, now),
                cancellationToken);

        var unfinished = await database.Games.AsNoTracking()
            .Where(game => game.Status == GameStatus.Starting || game.Status == GameStatus.Active)
            .OrderBy(game => game.Id)
            .Select(game => new { game.Id, game.Status })
            .ToListAsync(cancellationToken);

        var starting = 0;
        var cancelled = 0;
        var activeCandidates = new List<Guid>();

        foreach (var candidate in unfinished)
        {
            try
            {
                var result = await ValidateGameAsync(candidate.Id, candidate.Status, now, cancellationToken);
                if (result.Cancelled)
                    cancelled++;
                else if (result.Recovered)
                {
                    if (candidate.Status == GameStatus.Starting)
                        starting++;
                    else
                        activeCandidates.Add(candidate.Id);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception,
                    "Recovery validation for game {GameId} failed; leaving it for the polling workers.",
                    candidate.Id);
            }
        }

        database.ChangeTracker.Clear();

        // Advance an expired phase at most once before the new phase is paused for reconnection.
        // A paused game is excluded by the timer's own query, so its stored grace is preserved.
        var transitions = await timer.ProcessDueAsync(cancellationToken);

        var presenceChanges = 0;
        var active = 0;
        foreach (var gameId in activeCandidates)
        {
            try
            {
                var changes = await RecoverPresenceAsync(gameId, now, cancellationToken);
                if (changes is null)
                    continue;
                presenceChanges += changes.Value;
                active++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception,
                    "Presence recovery for game {GameId} failed; leaving it for the polling workers.",
                    gameId);
            }
        }

        return new RecoveryReport(
            starting,
            active,
            cancelled,
            jobsRequeued,
            presenceChanges,
            unsent,
            transitions);
    }

    private async Task<int> RequeueExpiredLeasesAsync(DateTime now, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var expired = await database.GenerationJobs
                .Where(job => job.Status == JobStatus.Running
                    && (job.LeaseUntil == null || job.LeaseUntil <= now))
                .ToListAsync(cancellationToken);

            foreach (var job in expired)
            {
                job.Status = JobStatus.Pending;
                job.LeaseUntil = null;
                job.LeaseOwner = null;
            }

            if (expired.Count > 0)
                await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return expired.Count;
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<(bool Recovered, bool Cancelled)> ValidateGameAsync(
        Guid gameId,
        GameStatus status,
        DateTime now,
        CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var game = await games.GetGameForUpdateAsync(gameId, cancellationToken);
            if (game is null || (game.Status != GameStatus.Starting && game.Status != GameStatus.Active))
            {
                await unitOfWork.CommitAsync(cancellationToken);
                database.ChangeTracker.Clear();
                return (false, false);
            }

            var safe = game.Status == GameStatus.Starting
                ? await IsStartingGameRecoverableAsync(game, cancellationToken)
                : await IsActiveGameRecoverableAsync(game, now, cancellationToken);

            if (!safe)
            {
                var nextVersion = checked(game.StateVersion + 1);
                var result = await cancellation.CancelAsync(
                    game, CancellationReasons.UnsafeRecovery, now, nextVersion, cancellationToken);
                game.StateVersion = nextVersion;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                database.ChangeTracker.Clear();
                return (false, result.Cancelled);
            }

            await unitOfWork.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return (true, false);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            database.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<int?> RecoverPresenceAsync(
        Guid gameId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var game = await games.GetGameForUpdateAsync(gameId, cancellationToken);
            if (game is null || game.Status != GameStatus.Active)
            {
                await unitOfWork.CommitAsync(cancellationToken);
                database.ChangeTracker.Clear();
                return null;
            }

            var nextVersion = checked(game.StateVersion + 1);
            var changes = await presence.RecoverAsync(game, now, nextVersion, cancellationToken);
            game.StateVersion = nextVersion;

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return changes;
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            database.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<bool> IsStartingGameRecoverableAsync(
        Game game, CancellationToken cancellationToken)
    {
        var roomExists = await database.Rooms.AsNoTracking()
            .AnyAsync(room => room.Id == game.RoomId, cancellationToken);
        if (!roomExists)
            return false;

        var job = await database.GenerationJobs.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.GameId == game.Id, cancellationToken);
        if (job is null)
            return false;

        if (job.Status is JobStatus.Succeeded or JobStatus.Failed)
            return false;

        // RequeueExpiredLeasesAsync already cleared a missing or expired lease, so a Running
        // job at this point still owns a valid lease.
        return true;
    }

    private async Task<bool> IsActiveGameRecoverableAsync(
        Game game, DateTime now, CancellationToken cancellationToken)
    {
        if (game.PhaseEndsAt is null)
            return false;
        if (game.Round is < 1 or > GameRules.MaximumRounds)
            return false;
        if (!Enum.IsDefined(game.Phase))
            return false;
        if (game.CompletedAt is not null || game.Outcome is not null)
            return false;
        if (game.PauseStartedAt > now)
            return false;

        var total = game.Players.Count;
        if (total is < GameRules.MinimumPlayers or > GameRules.MaximumPlayers)
            return false;
        if (game.Players.Count(player => player.Role == GameRole.Criminal) != 1)
            return false;
        if (game.Players.Count(player => player.Role == GameRole.Detective) != GameRules.DetectiveCount(total))
            return false;
        if (game.Players.Any(player => player.Role == GameRole.Criminal
                && (player.DepartedAt is not null || !player.IsActive)))
            return false;
        if (!game.Players.Any(player => player.Role == GameRole.Detective
                && player.DepartedAt is null && player.IsActive))
            return false;
        if (game.Players.Where(player => player.Role is GameRole.Innocent or GameRole.Criminal)
            .Any(player => string.IsNullOrWhiteSpace(player.PrivateScript)
                || string.IsNullOrWhiteSpace(player.CharacterKey)))
            return false;
        if (game.Players.Any(player => player.GraceUntil is not null && !player.GraceUsed && !player.GraceFromRecovery))
            return false;
        if (game.Players.Any(player => player.DepartedAt is not null && player.IsActive))
            return false;
        if (game.PauseStartedAt is null && game.Players.Any(player => player.GraceUntil is not null))
            return false;

        if (!await database.GameCases.AsNoTracking().AnyAsync(caseRow => caseRow.GameId == game.Id, cancellationToken))
            return false;
        if (!await database.GameClues.AsNoTracking().AnyAsync(clue => clue.GameId == game.Id, cancellationToken))
            return false;

        try
        {
            SettingsValidator.Parse(game.SettingsJson);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }

        return true;
    }
}
