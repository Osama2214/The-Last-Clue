using LastClue.Application.Domain;
using LastClue.Application.Gameplay;

namespace LastClue.Application.Tests;

/// <summary>
/// P2-T3-02 — the shared-pause grace rules: one window per player, one pause for overlapping
/// windows, and the actual pause interval added once on resume.
/// </summary>
public sealed class ReconnectGraceTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void First_loss_consumes_the_single_grace_and_pauses_the_shared_clock()
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == GameRole.Innocent);

        var started = ReconnectGrace.TryBegin(game, player, Now);

        Assert.True(started);
        Assert.True(player.GraceUsed);
        Assert.Equal(Now.AddSeconds(GameRules.ReconnectGraceSeconds), player.GraceUntil);
        Assert.Equal(Now, game.PauseStartedAt);
        Assert.Equal(Now.AddMinutes(10), game.PhaseEndsAt);
    }

    [Fact]
    public void Overlapping_losses_keep_the_first_pause_start()
    {
        var game = ActiveGame();
        var first = game.Players.First(item => item.Role == GameRole.Innocent);
        var second = game.Players.First(item => item.Role == GameRole.Criminal);

        Assert.True(ReconnectGrace.TryBegin(game, first, Now));
        Assert.True(ReconnectGrace.TryBegin(game, second, Now.AddSeconds(5)));

        Assert.Equal(Now, game.PauseStartedAt);
        Assert.Equal(Now.AddSeconds(GameRules.ReconnectGraceSeconds), first.GraceUntil);
        Assert.Equal(Now.AddSeconds(5 + GameRules.ReconnectGraceSeconds), second.GraceUntil);
    }

    [Fact]
    public void Repeat_loss_after_the_window_is_used_is_not_a_grace()
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == GameRole.Innocent);
        player.GraceUsed = true;

        var started = ReconnectGrace.TryBegin(game, player, Now);

        Assert.False(started);
        Assert.Null(player.GraceUntil);
        Assert.Null(game.PauseStartedAt);
    }

    [Fact]
    public void Resume_adds_the_actual_pause_interval_once()
    {
        var game = ActiveGame();
        var first = game.Players.First(item => item.Role == GameRole.Innocent);
        var second = game.Players.First(item => item.Role == GameRole.Criminal);
        var deadline = game.PhaseEndsAt!.Value;

        Assert.True(ReconnectGrace.TryBegin(game, first, Now));
        Assert.True(ReconnectGrace.TryBegin(game, second, Now.AddSeconds(5)));

        Assert.False(ReconnectGrace.End(game, first, Now.AddSeconds(30)));
        Assert.Equal(Now, game.PauseStartedAt);

        Assert.True(ReconnectGrace.End(game, second, Now.AddSeconds(45)));
        Assert.Null(game.PauseStartedAt);
        Assert.Equal(deadline.AddSeconds(45), game.PhaseEndsAt);
        Assert.Null(first.GraceUntil);
        Assert.Null(second.GraceUntil);
    }

    [Theory]
    [InlineData(GameRole.Detective)]
    [InlineData(GameRole.Criminal)]
    [InlineData(GameRole.Innocent)]
    public void Every_role_gets_the_same_pause_and_grace(GameRole role)
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == role);

        var started = ReconnectGrace.TryBegin(game, player, Now);

        Assert.True(started);
        Assert.Equal(Now, game.PauseStartedAt);
        Assert.Equal(Now.AddSeconds(GameRules.ReconnectGraceSeconds), player.GraceUntil);
    }

    [Fact]
    public void End_without_a_pause_only_clears_the_grace()
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == GameRole.Innocent);
        player.GraceUsed = true;
        player.GraceUntil = Now.AddSeconds(30);
        game.PauseStartedAt = null;

        var resumed = ReconnectGrace.End(game, player, Now.AddSeconds(10));

        Assert.False(resumed);
        Assert.Null(player.GraceUntil);
        Assert.Null(game.PauseStartedAt);
    }

    [Fact]
    public void A_quick_reconnect_gives_the_grace_back()
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == GameRole.Innocent);
        Assert.True(ReconnectGrace.TryBegin(game, player, Now));

        var resumed = ReconnectGrace.Reconnect(game, player, Now.AddSeconds(GameRules.QuickReconnectSeconds));

        Assert.True(resumed);
        Assert.False(player.GraceUsed);
        Assert.Equal(1, player.QuickReconnects);
        Assert.Null(player.GraceUntil);
        Assert.Null(game.PauseStartedAt);
        Assert.True(ReconnectGrace.TryBegin(game, player, Now.AddSeconds(30)));
    }

    [Fact]
    public void A_slow_reconnect_spends_the_grace()
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == GameRole.Innocent);
        Assert.True(ReconnectGrace.TryBegin(game, player, Now));

        ReconnectGrace.Reconnect(game, player, Now.AddSeconds(GameRules.QuickReconnectSeconds + 1));

        Assert.True(player.GraceUsed);
        Assert.Equal(0, player.QuickReconnects);
        Assert.False(ReconnectGrace.TryBegin(game, player, Now.AddSeconds(30)));
    }

    [Fact]
    public void Quick_reconnects_stop_refunding_after_the_limit()
    {
        var game = ActiveGame();
        var player = game.Players.First(item => item.Role == GameRole.Innocent);
        var at = Now;

        for (var i = 0; i < GameRules.MaxQuickReconnects; i++)
        {
            Assert.True(ReconnectGrace.TryBegin(game, player, at));
            ReconnectGrace.Reconnect(game, player, at.AddSeconds(1));
            Assert.False(player.GraceUsed);
            at = at.AddMinutes(1);
        }

        Assert.True(ReconnectGrace.TryBegin(game, player, at));
        ReconnectGrace.Reconnect(game, player, at.AddSeconds(1));

        Assert.True(player.GraceUsed);
        Assert.Equal(GameRules.MaxQuickReconnects, player.QuickReconnects);
    }

    [Fact]
    public void A_restart_window_neither_spends_nor_refunds_the_grace()
    {
        var game = ActiveGame();
        var fresh = game.Players.First(item => item.Role == GameRole.Innocent);
        var spent = game.Players.First(item => item.Role == GameRole.Criminal);
        spent.GraceUsed = true;

        ReconnectGrace.BeginRecovery(game, fresh, Now);
        ReconnectGrace.BeginRecovery(game, spent, Now);

        Assert.False(fresh.GraceUsed);
        Assert.True(fresh.GraceFromRecovery);
        Assert.Equal(Now, game.PauseStartedAt);

        ReconnectGrace.Reconnect(game, fresh, Now.AddSeconds(30));
        ReconnectGrace.Reconnect(game, spent, Now.AddSeconds(1));

        Assert.False(fresh.GraceUsed);
        Assert.True(spent.GraceUsed);
        Assert.Equal(0, spent.QuickReconnects);
        Assert.False(spent.GraceFromRecovery);
        Assert.Null(game.PauseStartedAt);
    }

    private static Game ActiveGame()
    {
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = Guid.NewGuid(),
            Number = 1,
            Status = GameStatus.Active,
            Round = 1,
            Phase = Phase.Questioning,
            PhaseEndsAt = Now.AddMinutes(10),
            StateVersion = 1,
            SettingsJson = "{}",
            CreatedAt = Now
        };

        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "detective", Role = GameRole.Detective,
            PrivateScript = string.Empty, IsActive = true
        });
        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "criminal", Role = GameRole.Criminal,
            CharacterKey = "archivist", PrivateScript = "script", IsActive = true
        });
        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "innocent", Role = GameRole.Innocent,
            CharacterKey = "curator", PrivateScript = "script", IsActive = true
        });
        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "innocent-2", Role = GameRole.Innocent,
            CharacterKey = "technician", PrivateScript = "script", IsActive = true
        });
        return game;
    }
}
