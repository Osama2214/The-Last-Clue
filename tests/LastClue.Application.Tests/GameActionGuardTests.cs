using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Security;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class GameActionGuardTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task A_detective_action_is_allowed_for_an_active_detective()
    {
        var game = Game();
        var guard = Guard();

        var player = await guard.RequireDetectiveAsync(
            game, "detective", 1, Phase.Statements, 10, Now);

        Assert.Equal("detective", player.UserId);
    }

    [Fact]
    public async Task A_suspect_action_rejects_a_detective()
    {
        var game = Game();
        var guard = Guard();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            guard.RequireSuspectAsync(game, "detective", 1, Phase.Statements, 10, Now));
    }

    [Theory]
    [InlineData("suspect")]
    [InlineData("criminal")]
    public async Task A_suspect_action_allows_an_innocent_or_criminal(string userId)
    {
        var game = Game();
        var guard = Guard();

        var player = await guard.RequireSuspectAsync(game, userId, 1, Phase.Statements, 10, Now);

        Assert.Equal(userId, player.UserId);
    }

    [Fact]
    public async Task A_nonmember_is_not_found()
    {
        var game = Game();
        var guard = Guard();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            guard.RequireDetectiveAsync(game, "outsider", 1, Phase.Statements, 10, Now));
    }

    [Fact]
    public async Task An_arrested_player_is_forbidden()
    {
        var game = Game();
        var guard = Guard();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            guard.RequireSuspectAsync(game, "arrested", 1, Phase.Statements, 10, Now));
    }

    [Fact]
    public async Task A_wrong_phase_is_a_conflict()
    {
        var game = Game();
        var guard = Guard();

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Questioning, 10, Now));

        Assert.Equal(DomainErrorCode.PhaseChanged, exception.Code);
        Assert.Equal(10L, exception.CurrentStateVersion);
    }

    [Fact]
    public async Task A_wrong_round_is_a_conflict()
    {
        var game = Game();
        var guard = Guard();

        await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 2, Phase.Statements, 10, Now));
    }

    [Fact]
    public async Task A_paused_game_is_a_conflict()
    {
        var game = Game();
        GameStateMachine.ApplyPause(game, Now.AddSeconds(-1));
        var guard = Guard();

        await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Statements, 10, Now));
    }

    [Fact]
    public async Task An_expired_deadline_is_a_conflict()
    {
        var game = Game(deadline: Now.AddSeconds(-1));
        var guard = Guard();

        await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Statements, 10, Now));
    }

    [Fact]
    public async Task A_future_version_is_a_conflict()
    {
        var game = Game();
        var guard = Guard();

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Statements, 11, Now));

        Assert.Equal(DomainErrorCode.PhaseChanged, exception.Code);
        Assert.Equal(10L, exception.CurrentStateVersion);
    }

    [Fact]
    public async Task A_stale_version_is_allowed_when_round_and_phase_still_match()
    {
        var game = Game();
        var guard = Guard();

        var player = await guard.RequireDetectiveAsync(
            game, "detective", 1, Phase.Statements, 9, Now);

        Assert.Equal("detective", player.UserId);
    }

    [Fact]
    public async Task A_stale_version_is_rejected_when_the_phase_no_longer_matches()
    {
        var game = Game();
        var guard = Guard();

        await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Questioning, 9, Now));
    }

    [Fact]
    public async Task A_completed_game_is_a_conflict()
    {
        var game = Game(status: GameStatus.Completed);
        var guard = Guard();

        await Assert.ThrowsAsync<ConflictException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Statements, 10, Now));
    }

    [Fact]
    public async Task A_blocked_account_is_forbidden()
    {
        var game = Game();
        var guard = Guard(blocked: true);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            guard.RequireDetectiveAsync(game, "detective", 1, Phase.Statements, 10, Now));
    }

    private static GameActionGuard Guard(bool blocked = false) =>
        new(new GameAuthorization(new UserRepository(blocked)));

    private static Game Game(
        byte round = 1,
        Phase phase = Phase.Statements,
        long version = 10,
        DateTime? deadline = null,
        GameStatus status = GameStatus.Active)
    {
        var game = new Game
        {
            Status = status,
            Round = round,
            Phase = phase,
            PhaseEndsAt = deadline ?? Now.AddMinutes(5),
            StateVersion = version,
            SettingsJson = SettingsDefaults.Json
        };
        game.Players.Add(new GamePlayer { UserId = "detective", Role = GameRole.Detective, IsActive = true });
        game.Players.Add(new GamePlayer { UserId = "suspect", Role = GameRole.Innocent, IsActive = true });
        game.Players.Add(new GamePlayer { UserId = "criminal", Role = GameRole.Criminal, IsActive = true });
        game.Players.Add(new GamePlayer
        {
            UserId = "arrested", Role = GameRole.Innocent, IsActive = true, IsArrested = true
        });
        return game;
    }

    private sealed class UserRepository(bool blocked) : IUserRepository
    {
        public Task<UserSummary?> GetUserAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult<UserSummary?>(new(userId, "Test", "seed", blocked));
    }
}
