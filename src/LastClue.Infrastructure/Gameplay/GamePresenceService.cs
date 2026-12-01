using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Tracks one PlayerConnections row per live game connection and applies the shared-pause
/// reconnect rules. A member loses presence only when their last open connection closes; opening
/// or closing an extra tab changes nothing. Every transition is serialized on the game row and
/// writes its outbox events in the same transaction.
/// </summary>
internal sealed class GamePresenceService(
    IUnitOfWork unitOfWork,
    IGameRepository games,
    IDepartureService departure,
    IOutboxWriter outbox,
    AppDbContext database,
    IClock clock) : IGamePresenceService
{
    private const int MaxRetries = 2;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task RegisterAsync(
        Guid gameId,
        string userId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        Validate(gameId, userId, connectionId);

        for (var attempt = 0; ; attempt++)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
                var game = await games.GetGameForUpdateAsync(gameId, cancellationToken)
                    ?? throw new NotFoundException();
                var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
                    ?? throw new NotFoundException();
                var now = clock.UtcNow;

                if (player.DepartedAt is not null
                    || (player.GraceUntil is { } graceDeadline && graceDeadline <= now))
                    throw new ForbiddenException();

                await UpsertConnectionAsync(gameId, userId, connectionId, now, cancellationToken);
                var others = await database.PlayerConnections.CountAsync(connection =>
                    connection.GameId == gameId
                    && connection.UserId == userId
                    && connection.ClosedAt == null
                    && connection.ConnectionId != connectionId, cancellationToken);

                var changed = false;
                var resumed = false;
                var reason = ConnectionStatusReasons.Connected;

                if (player.GraceUntil is not null)
                {
                    reason = ConnectionStatusReasons.Reconnected;
                    resumed = ReconnectGrace.End(game, player, now);
                    changed = true;
                }
                else if (others == 0 && game.Status == GameStatus.Active)
                {
                    changed = true;
                }

                if (changed)
                {
                    var nextVersion = checked(game.StateVersion + 1);
                    game.StateVersion = nextVersion;
                    WriteStatus(game, player, ConnectionStatus.Connected, reason, nextVersion);
                    if (resumed)
                        WritePhaseChanged(game, nextVersion);
                }

                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                return;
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

    public async Task CloseAsync(
        Guid gameId,
        string userId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        Validate(gameId, userId, connectionId);

        for (var attempt = 0; ; attempt++)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
                var now = clock.UtcNow;
                var game = await games.GetGameForUpdateAsync(gameId, cancellationToken);
                var connection = await database.PlayerConnections
                    .SingleOrDefaultAsync(candidate => candidate.ConnectionId == connectionId, cancellationToken);

                if (connection is null || connection.ClosedAt is not null)
                {
                    await unitOfWork.CommitAsync(cancellationToken);
                    return;
                }

                connection.ClosedAt = now;

                if (game is null || connection.GameId != gameId || connection.UserId != userId)
                {
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                    await unitOfWork.CommitAsync(cancellationToken);
                    return;
                }

                var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId);
                if (player is null)
                {
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                    await unitOfWork.CommitAsync(cancellationToken);
                    return;
                }

                var others = await database.PlayerConnections.CountAsync(candidate =>
                    candidate.GameId == gameId
                    && candidate.UserId == userId
                    && candidate.ClosedAt == null
                    && candidate.ConnectionId != connectionId, cancellationToken);

                if (others > 0
                    || game.Status != GameStatus.Active
                    || player.DepartedAt is not null
                    || IsSpectator(player))
                {
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                    await unitOfWork.CommitAsync(cancellationToken);
                    return;
                }

                var nextVersion = checked(game.StateVersion + 1);
                var wasPaused = game.PauseStartedAt is not null;

                if (player.GraceUntil is not null)
                {
                    // The player disconnected again inside the window, or the window already
                    // expired and the timer has not fired yet. Either way the loss is final.
                    var reason = player.GraceUntil <= now
                        ? DepartureReason.GraceExpired
                        : DepartureReason.RepeatLoss;
                    await departure.DepartAsync(game, userId, reason, now, nextVersion, cancellationToken);
                }
                else if (!player.GraceUsed)
                {
                    ReconnectGrace.TryBegin(game, player, now);
                    WriteStatus(game, player, ConnectionStatus.Reconnecting,
                        ConnectionStatusReasons.LastConnectionLost, nextVersion);
                    if (!wasPaused)
                        WritePhaseChanged(game, nextVersion);
                }
                else
                {
                    await departure.DepartAsync(
                        game, userId, DepartureReason.RepeatLoss, now, nextVersion, cancellationToken);
                }

                game.StateVersion = nextVersion;
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                return;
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

    public async Task<int> RecoverAsync(
        Game game,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Status != GameStatus.Active)
            return 0;

        var openConnections = await database.PlayerConnections
            .Where(connection => connection.GameId == game.Id && connection.ClosedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var connection in openConnections)
            connection.ClosedAt = now;

        var wasPaused = game.PauseStartedAt is not null;
        var changes = 0;
        var resumedDuringLoop = false;

        foreach (var player in game.Players.OrderBy(player => player.UserId, StringComparer.Ordinal).ToArray())
        {
            if (player.DepartedAt is not null || IsSpectator(player))
                continue;

            if (player.GraceUntil is not null)
            {
                // The player was already inside the reconnect window when the host stopped.
                // Keep the stored deadline; do not restart or extend the window.
                continue;
            }

            if (!player.GraceUsed)
            {
                ReconnectGrace.TryBegin(game, player, now);
                WriteStatus(game, player, ConnectionStatus.Reconnecting,
                    ConnectionStatusReasons.Recovery, nextVersion);
                changes++;
                continue;
            }

            // The player already used the single window, so this restart loss is a departure.
            var pausedBeforeDeparture = game.PauseStartedAt is not null;
            await departure.DepartAsync(
                game, player.UserId, DepartureReason.RepeatLoss, now, nextVersion, cancellationToken);
            if (pausedBeforeDeparture && game.PauseStartedAt is null)
                resumedDuringLoop = true;
            changes++;
            if (game.Status != GameStatus.Active)
                return changes;
        }

        if (game.Status == GameStatus.Active
            && game.PauseStartedAt is not null
            && (!wasPaused || resumedDuringLoop))
        {
            WritePhaseChanged(game, nextVersion);
        }
        else if (changes == 0
            && game.Status == GameStatus.Active
            && game.PauseStartedAt is not null
            && !ReconnectGrace.HasOutstandingGrace(game))
        {
            // Every remaining player is a spectator and no window is outstanding: the stored
            // pause has nothing left to wait for.
            GameStateMachine.Resume(game, now);
            WritePhaseChanged(game, nextVersion);
        }

        return changes;
    }

    private async Task UpsertConnectionAsync(
        Guid gameId, string userId, string connectionId, DateTime now, CancellationToken cancellationToken)
    {
        var existing = await database.PlayerConnections
            .SingleOrDefaultAsync(candidate => candidate.ConnectionId == connectionId, cancellationToken);
        if (existing is null)
        {
            database.PlayerConnections.Add(new PlayerConnection
            {
                ConnectionId = connectionId,
                GameId = gameId,
                UserId = userId,
                LastSeenAt = now
            });
            return;
        }

        if (existing.GameId != gameId || existing.UserId != userId)
        {
            throw new InvalidOperationException(
                "The connection identifier is already registered for another game member.");
        }

        existing.ClosedAt = null;
        existing.LastSeenAt = now;
    }

    private void WriteStatus(
        Game game,
        GamePlayer player,
        ConnectionStatus state,
        string reason,
        long nextVersion) =>
        outbox.AddGame(
            game.Id,
            nextVersion,
            GameEvents.ConnectionStatusChanged,
            JsonSerializer.Serialize(
                new ConnectionStatusChangedDto(
                    game.Id,
                    player.UserId,
                    state.ToString(),
                    reason,
                    player.GraceUntil,
                    game.PauseStartedAt is not null,
                    game.PauseStartedAt,
                    game.PhaseEndsAt,
                    nextVersion),
                JsonOptions));

    private void WritePhaseChanged(Game game, long nextVersion) =>
        outbox.AddGame(
            game.Id,
            nextVersion,
            GameEvents.PhaseChanged,
            JsonSerializer.Serialize(new
            {
                gameId = game.Id,
                round = game.Round,
                phase = game.Phase.ToString(),
                deadline = game.PhaseEndsAt,
                isPaused = game.PauseStartedAt is not null,
                stateVersion = nextVersion
            }, JsonOptions));

    private static bool IsSpectator(GamePlayer player) => !player.IsActive || player.IsArrested;

    private static void Validate(Guid gameId, string userId, string connectionId)
    {
        if (gameId == Guid.Empty)
            throw new ArgumentException("A presence change requires a game ID.", nameof(gameId));
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
    }
}
