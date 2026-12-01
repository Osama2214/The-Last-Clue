using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Security;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// The one cancellation routine used by every cancel cause. It writes no score or achievement, it
/// discards pending score events, it never reveals the solution, and it is safe to call twice.
/// </summary>
internal sealed class GameCancellationService(
    IUnitOfWork unitOfWork,
    IGameRepository games,
    IScoreRepository scores,
    GameRoomCompletion rooms,
    IClock clock) : IGameCancellationService
{
    private const int MaximumReasonLength = 200;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<CancellationResult> CancelAsync(
        Guid gameId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (gameId == Guid.Empty)
            throw new ArgumentException("A cancellation requires a game ID.", nameof(gameId));
        var safeReason = RequireReason(reason);

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var game = await games.GetGameForUpdateAsync(gameId, cancellationToken)
                ?? throw new NotFoundException();

            if (game.Status == GameStatus.Cancelled)
            {
                await unitOfWork.CommitAsync(cancellationToken);
                return new CancellationResult(false, game.Id, game.CancellationReason);
            }

            if (game.Status == GameStatus.Completed)
            {
                await unitOfWork.CommitAsync(cancellationToken);
                return new CancellationResult(false, game.Id, null);
            }

            var now = clock.UtcNow;
            var nextVersion = checked(game.StateVersion + 1);
            var result = await CancelCoreAsync(game, safeReason, now, nextVersion, cancellationToken);
            game.StateVersion = nextVersion;

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<CancellationResult> CancelAsync(
        Game game,
        string reason,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var safeReason = RequireReason(reason);

        if (game.Status == GameStatus.Cancelled)
            return new CancellationResult(false, game.Id, game.CancellationReason);

        if (game.Status == GameStatus.Completed)
            return new CancellationResult(false, game.Id, null);

        return await CancelCoreAsync(game, safeReason, now, nextVersion, cancellationToken);
    }

    private async Task<CancellationResult> CancelCoreAsync(
        Game game,
        string safeReason,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken)
    {
        game.Status = GameStatus.Cancelled;
        game.CancellationReason = safeReason;
        game.CompletedAt = now;
        game.PhaseEndsAt = null;
        game.PauseStartedAt = null;

        var pending = await scores.GetPendingScoreEventsAsync(game.Id, cancellationToken);
        if (pending.Count > 0)
            scores.RemovePendingScoreEvents(pending);

        var cancelled = new OutboxMessage
        {
            Audience = OutboxAudience.Public,
            EventType = GameEvents.GameCancelled,
            PayloadJson = JsonSerializer.Serialize(new
            {
                gameId = game.Id,
                reason = safeReason,
                stateVersion = nextVersion
            }, JsonOptions),
            GameId = game.Id,
            StateVersion = nextVersion,
            CreatedAt = now
        };
        games.AddOutboxMessage(cancelled);

        await rooms.ReturnToLobbyAsync(game.RoomId, cancellationToken);
        return new CancellationResult(true, game.Id, safeReason);
    }

    private static string RequireReason(string? reason)
    {
        var value = InputRules.Trim(reason);
        if (value.Length == 0)
            throw new ValidationException("A cancellation reason is required.");
        if (value.Length > MaximumReasonLength)
            throw new ValidationException("The cancellation reason is too long.");
        return value;
    }
}
