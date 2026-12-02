using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;

namespace LastClue.Application.Commands;

public sealed record GameCommandResponse(int StatusCode, JsonElement Body);

public sealed record GameCommandChange(GameCommandResponse Response, IReadOnlyList<OutboxMessage> Events);

public sealed record GameStartChange(Guid GameId, GameCommandResponse Response);

public sealed class GameCommandRunner(
    IUnitOfWork unitOfWork, IGameRepository games, IActionReceiptService receipts, IClock clock)
{
    private const int MaxRetries = 2;

    /// <summary>
    /// Runs one idempotent game change with the strict version rule. Use this for commands
    /// whose caller observed an exact version, including timer-driven transitions.
    /// </summary>
    public Task<GameCommandResponse> ExecuteGameAsync(
        GameCommandRequest request,
        Func<Game, CancellationToken, Task> authorize,
        Func<Game, DateTime, long, CancellationToken, Task<GameCommandChange>> apply,
        CancellationToken cancellationToken = default) =>
        ExecuteCoreAsync(request, authorize, null, requireExactVersion: true, apply, cancellationToken);

    /// <summary>
    /// Runs one player action. The guard runs inside the same serialized transaction after
    /// the replay check and may accept an older version when the requested round and phase
    /// still match. A replayed idempotency key returns the saved authorized response and
    /// never applies the action again.
    /// </summary>
    public Task<GameCommandResponse> ExecuteGameActionAsync(
        GameCommandRequest request,
        Func<Game, CancellationToken, Task> authorize,
        Func<Game, DateTime, CancellationToken, Task> guard,
        Func<Game, DateTime, long, CancellationToken, Task<GameCommandChange>> apply,
        CancellationToken cancellationToken = default) =>
        ExecuteCoreAsync(request, authorize, guard ?? throw new ArgumentNullException(nameof(guard)),
            requireExactVersion: false, apply, cancellationToken);

    /// <summary>
    /// Runs one system transition (the phase timer) without an idempotency receipt. The
    /// caller supplies the exact version it observed; a newer version is a conflict and the
    /// transition is skipped.
    /// </summary>
    public async Task<GameCommandResponse> ExecuteSystemAsync(
        Guid gameId,
        long expectedVersion,
        string operation,
        Func<Game, DateTime, long, CancellationToken, Task<GameCommandChange>> apply,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(apply);

        for (var attempt = 0; ; attempt++)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
                var game = await games.GetGameForUpdateAsync(gameId, cancellationToken)
                    ?? throw new NotFoundException();
                if (game.StateVersion != expectedVersion)
                {
                    throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
                }

                var now = clock.UtcNow;
                var nextVersion = checked(game.StateVersion + 1);
                var change = await apply(game, now, nextVersion, cancellationToken);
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

    /// <summary>Runs room startup writes. The handler locks the room, rechecks start rules and stages the game and events.</summary>
    public Task<GameCommandResponse> ExecuteStartAsync(
        GameCommandRequest request,
        Func<Guid?, CancellationToken, Task> authorize,
        Func<DateTime, CancellationToken, Task<GameStartChange>> start,
        CancellationToken cancellationToken = default)
    {
        if (request.GameId is not null)
            throw new ArgumentException("A start command creates a new game.", nameof(request));

        return ExecuteAsync(request, async (saved, token) =>
        {
            await authorize(saved?.GameId, token);
            if (saved is not null)
                return (saved.GameId, ReadResponse(saved));

            var change = await start(clock.UtcNow, token);
            if (change.GameId == Guid.Empty)
                throw new InvalidOperationException("A start command must return its new game ID.");

            return (change.GameId, change.Response);
        }, cancellationToken);
    }

    private Task<GameCommandResponse> ExecuteCoreAsync(
        GameCommandRequest request,
        Func<Game, CancellationToken, Task> authorize,
        Func<Game, DateTime, CancellationToken, Task>? guard,
        bool requireExactVersion,
        Func<Game, DateTime, long, CancellationToken, Task<GameCommandChange>> apply,
        CancellationToken cancellationToken)
    {
        var gameId = request.GameId ?? throw new ArgumentException("A game command requires a game ID.", nameof(request));

        return ExecuteAsync(request, async (saved, token) =>
        {
            var game = await games.GetGameForUpdateAsync(gameId, token) ?? throw new NotFoundException();
            await authorize(game, token);
            if (saved is not null)
                return (gameId, ReadResponse(saved));

            var now = clock.UtcNow;
            if (requireExactVersion && game.StateVersion != request.ExpectedVersion)
                throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

            if (guard is not null)
                await guard(game, now, token);

            var nextVersion = checked(game.StateVersion + 1);
            var change = await apply(game, now, nextVersion, token);
            game.StateVersion = nextVersion;
            foreach (var message in change.Events)
            {
                message.RoomId = null;
                message.GameId = game.Id;
                message.StateVersion = nextVersion;
                message.CreatedAt = now;
                games.AddOutboxMessage(message);
            }

            return (gameId, change.Response);
        }, cancellationToken);
    }

    private async Task<GameCommandResponse> ExecuteAsync(
        GameCommandRequest request,
        Func<ActionReceipt?, CancellationToken, Task<(Guid? GameId, GameCommandResponse Response)>> execute,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
                var saved = await receipts.TryGetAsync(
                    request.UserId, request.RequestId, request.PayloadHash, cancellationToken);
                var result = await execute(saved, cancellationToken);
                if (saved is null)
                {
                    if (result.Response.StatusCode is < 200 or >= 300 || result.Response.Body.ValueKind == JsonValueKind.Undefined)
                        throw new InvalidOperationException("A completed game command must return a successful JSON response.");

                    receipts.Add(new ActionReceipt
                    {
                        UserId = request.UserId,
                        RequestId = request.RequestId,
                        GameId = result.GameId,
                        PayloadHash = request.PayloadHash,
                        ResponseJson = JsonSerializer.Serialize(result.Response),
                        CreatedAt = clock.UtcNow
                    });
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }
                await unitOfWork.CommitAsync(cancellationToken);
                return result.Response;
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

    private static GameCommandResponse ReadResponse(ActionReceipt receipt) =>
        JsonSerializer.Deserialize<GameCommandResponse>(receipt.ResponseJson)
        ?? throw new InvalidOperationException("The stored command response is invalid.");
}
