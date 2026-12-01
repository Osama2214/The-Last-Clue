using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Security;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Runs inside the SQL-serialized game transaction and rechecks every rule that decides
/// whether a round action may be applied: account, membership, role, active status, shared
/// pause, round, phase, server deadline and the expected state version.
///
/// A stale client version is accepted only when the requested round and phase still match
/// and every current check passes. A future version or a different round/phase returns 409.
/// Timer transitions do not use this guard: they require the exact version they observed.
/// </summary>
public sealed class GameActionGuard(IGameAuthorization authorization)
{
    private static readonly GameRole[] DetectiveRoles = [GameRole.Detective];
    private static readonly GameRole[] SuspectRoles = [GameRole.Innocent, GameRole.Criminal];

    /// <summary>Authorizes a detective action in the requested round and phase.</summary>
    public Task<GamePlayer> RequireDetectiveAsync(
        Game game,
        string userId,
        byte round,
        Phase phase,
        long expectedStateVersion,
        DateTime now,
        CancellationToken cancellationToken = default) =>
        RequireAsync(game, userId, DetectiveRoles, round, phase, expectedStateVersion, now, cancellationToken);

    /// <summary>Authorizes an innocent or criminal suspect action in the requested round and phase.</summary>
    public Task<GamePlayer> RequireSuspectAsync(
        Game game,
        string userId,
        byte round,
        Phase phase,
        long expectedStateVersion,
        DateTime now,
        CancellationToken cancellationToken = default) =>
        RequireAsync(game, userId, SuspectRoles, round, phase, expectedStateVersion, now, cancellationToken);

    private async Task<GamePlayer> RequireAsync(
        Game game,
        string userId,
        GameRole[] roles,
        byte round,
        Phase phase,
        long expectedStateVersion,
        DateTime now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        await authorization.RequirePlayerAccountAsync(userId, cancellationToken);

        var player = authorization.RequireMember(game, userId);
        if (!roles.Contains(player.Role))
        {
            throw new ForbiddenException();
        }

        authorization.RequireActive(game, player);
        authorization.RequireNotPaused(game);

        if (game.Round != round || game.Phase != phase)
        {
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        }

        if (game.PhaseEndsAt is not { } deadline || now >= deadline)
        {
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        }

        // A future version is always stale. An older version is allowed only because the
        // round and phase above still match and every current check has passed.
        if (expectedStateVersion > game.StateVersion)
        {
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        }

        return player;
    }
}
