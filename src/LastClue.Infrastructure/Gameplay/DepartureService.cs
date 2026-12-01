using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Applies the departure rules on the server. A departed innocent becomes inactive while the
/// same case continues; a departed criminal or detective cancels the game without points or a
/// solution; a spectator departure changes nothing. A host is treated exactly like any other
/// member. Every departure is recorded once and publishes a public presence event.
/// </summary>
internal sealed class DepartureService(
    IUnitOfWork unitOfWork,
    IGameRepository games,
    IGameCancellationService cancellation,
    IOutboxWriter outbox,
    IClock clock) : IDepartureService
{
    private const int MaxRetries = 2;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<DepartureResult> DepartAsync(
        Guid gameId,
        string userId,
        DepartureReason reason,
        CancellationToken cancellationToken = default)
    {
        if (gameId == Guid.Empty)
            throw new ArgumentException("A departure requires a game ID.", nameof(gameId));
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        for (var attempt = 0; ; attempt++)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
                var game = await games.GetGameForUpdateAsync(gameId, cancellationToken)
                    ?? throw new NotFoundException();
                var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
                    ?? throw new NotFoundException();

                if (game.Status is GameStatus.Completed or GameStatus.Cancelled)
                    throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

                if (player.DepartedAt is not null || IsSpectator(player))
                {
                    await unitOfWork.CommitAsync(cancellationToken);
                    return new DepartureResult(false, game.Id, false, null);
                }

                var now = clock.UtcNow;
                var nextVersion = checked(game.StateVersion + 1);
                var result = await DepartCoreAsync(game, player, reason, now, nextVersion, cancellationToken);
                game.StateVersion = nextVersion;

                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
                return result;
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

    public async Task<DepartureResult> DepartAsync(
        Game game,
        string userId,
        DepartureReason reason,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        if (game.Status is GameStatus.Completed or GameStatus.Cancelled)
            return new DepartureResult(false, game.Id, false, null);

        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();

        if (player.DepartedAt is not null || IsSpectator(player))
            return new DepartureResult(false, game.Id, false, null);

        return await DepartCoreAsync(game, player, reason, now, nextVersion, cancellationToken);
    }

    private async Task<DepartureResult> DepartCoreAsync(
        Game game,
        GamePlayer player,
        DepartureReason reason,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken)
    {
        player.DepartedAt = now;
        player.IsActive = false;
        player.GraceUntil = null;

        outbox.AddGame(
            game.Id,
            nextVersion,
            GameEvents.ConnectionStatusChanged,
            JsonSerializer.Serialize(
                Status(game, player, ConnectionStatus.Inactive, reason.ToWire(), nextVersion),
                JsonOptions));

        if (player.Role is GameRole.Criminal or GameRole.Detective)
        {
            var cancellationReason = reason switch
            {
                DepartureReason.GraceExpired => CancellationReasons.EssentialPlayerGraceExpired,
                DepartureReason.RepeatLoss => CancellationReasons.EssentialPlayerConnectionLost,
                _ => CancellationReasons.EssentialPlayerDeparted
            };
            var cancelled = await cancellation.CancelAsync(
                game, cancellationReason, now, nextVersion, cancellationToken);
            return new DepartureResult(true, game.Id, cancelled.Cancelled, cancelled.Reason);
        }

        var resumed = ReconnectGrace.End(game, player, now);
        if (resumed)
            WritePhaseChanged(game, nextVersion);

        return new DepartureResult(true, game.Id, false, null);
    }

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

    private static ConnectionStatusChangedDto Status(
        Game game,
        GamePlayer player,
        ConnectionStatus state,
        string reason,
        long nextVersion) =>
        new(
            game.Id,
            player.UserId,
            state.ToString(),
            reason,
            player.GraceUntil,
            game.PauseStartedAt is not null,
            game.PauseStartedAt,
            game.PhaseEndsAt,
            nextVersion);

    private static bool IsSpectator(GamePlayer player) =>
        !player.IsActive || player.IsArrested;
}
