using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class GameStateMachineTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(1, Phase.Briefing, 1, Phase.Statements)]
    [InlineData(1, Phase.Statements, 1, Phase.Questioning)]
    [InlineData(1, Phase.Questioning, 1, Phase.ClueRelease)]
    [InlineData(1, Phase.ClueRelease, 1, Phase.Accusation)]
    [InlineData(1, Phase.Accusation, 2, Phase.Briefing)]
    [InlineData(2, Phase.Accusation, 3, Phase.Briefing)]
    public void Every_phase_transition_is_legal(byte round, Phase phase, byte expectedRound, Phase expectedPhase)
    {
        var game = ActiveGame(round, phase, Now.AddSeconds(-1));

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(GameTransitionKind.Advanced, transition.Kind);
        Assert.Equal(expectedRound, transition.Round);
        Assert.Equal(expectedPhase, transition.Phase);
        Assert.NotNull(transition.PhaseEndsAt);
        Assert.Equal(phase, transition.FromPhase);
    }

    [Fact]
    public void Transition_flags_identify_clue_release_and_accusation_exit()
    {
        var questioning = ActiveGame(1, Phase.Questioning, Now.AddSeconds(-1));
        var toClueRelease = GameStateMachine.For(questioning).Next(questioning, Now);
        Assert.True(toClueRelease.EnteredClueRelease);
        Assert.False(toClueRelease.LeftAccusation);

        var accusation = ActiveGame(1, Phase.Accusation, Now.AddSeconds(-1));
        var toNextRound = GameStateMachine.For(accusation).Next(accusation, Now);
        Assert.False(toNextRound.EnteredClueRelease);
        Assert.True(toNextRound.LeftAccusation);
    }

    [Fact]
    public void Round_three_accusation_returns_rounds_exhausted()
    {
        var game = ActiveGame(3, Phase.Accusation, Now.AddSeconds(-1));

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(GameTransitionKind.RoundsExhausted, transition.Kind);
        Assert.True(transition.RoundsExhausted);
        Assert.True(transition.IsTerminal);
        Assert.Equal(3, transition.Round);
        Assert.Equal(Phase.Accusation, transition.Phase);
    }

    [Fact]
    public void A_game_that_is_not_due_does_not_advance()
    {
        var game = ActiveGame(1, Phase.Briefing, Now.AddSeconds(30));

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(GameTransitionKind.Unchanged, transition.Kind);
        Assert.False(transition.Changed);
        Assert.Equal(1, transition.Round);
        Assert.Equal(Phase.Briefing, transition.Phase);
    }

    [Fact]
    public void A_paused_game_does_not_advance()
    {
        var game = ActiveGame(1, Phase.Statements, Now.AddSeconds(-1));
        GameStateMachine.ApplyPause(game, Now.AddSeconds(-5));

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(GameTransitionKind.Unchanged, transition.Kind);
        Assert.Equal(Phase.Statements, game.Phase);
    }

    [Theory]
    [InlineData(GameStatus.Completed)]
    [InlineData(GameStatus.Cancelled)]
    public void Terminal_states_do_not_advance(GameStatus status)
    {
        var game = ActiveGame(1, Phase.Briefing, Now.AddSeconds(-1));
        game.Status = status;

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(GameTransitionKind.Terminal, transition.Kind);
        Assert.True(transition.IsTerminal);
    }

    [Fact]
    public void A_starting_game_does_not_advance()
    {
        var game = ActiveGame(1, Phase.Briefing, Now.AddSeconds(-1));
        game.Status = GameStatus.Starting;

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(GameTransitionKind.Unchanged, transition.Kind);
    }

    [Fact]
    public void Phase_durations_come_from_the_frozen_settings()
    {
        var defaults = SettingsValidator.Parse(SettingsDefaults.Json);
        var settings = defaults with
        {
            PhaseSeconds = new PhaseSeconds(5, 10, 15, 20, 25)
        };
        var game = ActiveGame(1, Phase.Briefing, Now.AddSeconds(-1));
        game.SettingsJson = JsonSerializer.Serialize(settings, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        var transition = GameStateMachine.For(game).Next(game, Now);

        Assert.Equal(Phase.Statements, transition.Phase);
        Assert.Equal(Now.AddSeconds(10), transition.PhaseEndsAt!.Value);
    }

    [Fact]
    public void Pause_freezes_the_deadline_and_resume_adds_the_actual_interval()
    {
        var game = ActiveGame(1, Phase.Statements, Now.AddSeconds(30));
        var pauseAt = Now.AddSeconds(10);

        GameStateMachine.ApplyPause(game, pauseAt);
        Assert.Equal(pauseAt, game.PauseStartedAt);
        Assert.Equal(Now.AddSeconds(30), game.PhaseEndsAt!.Value);

        GameStateMachine.Resume(game, Now.AddSeconds(40));

        Assert.Null(game.PauseStartedAt);
        Assert.Equal(Now.AddSeconds(60), game.PhaseEndsAt!.Value);
    }

    [Fact]
    public void Pause_is_idempotent_and_resume_without_pause_is_a_no_op()
    {
        var game = ActiveGame(1, Phase.Questioning, Now.AddSeconds(30));

        GameStateMachine.ApplyPause(game, Now);
        GameStateMachine.ApplyPause(game, Now.AddSeconds(5));
        Assert.Equal(Now, game.PauseStartedAt);

        GameStateMachine.Resume(game, Now.AddSeconds(10));
        Assert.Null(game.PauseStartedAt);

        var deadline = game.PhaseEndsAt;
        GameStateMachine.Resume(game, Now.AddSeconds(20));
        Assert.Equal(deadline, game.PhaseEndsAt);
    }

    [Fact]
    public void Invalid_frozen_settings_are_rejected_when_the_machine_is_created()
    {
        var game = ActiveGame(1, Phase.Briefing, Now.AddSeconds(-1));
        game.SettingsJson = "{}";

        Assert.Throws<ValidationException>(() => GameStateMachine.For(game));
    }

    private static Game ActiveGame(byte round, Phase phase, DateTime deadline) =>
        new()
        {
            Id = Guid.NewGuid(),
            RoomId = Guid.NewGuid(),
            Number = 1,
            Status = GameStatus.Active,
            Round = round,
            Phase = phase,
            PhaseEndsAt = deadline,
            SettingsVersionId = Guid.NewGuid(),
            SettingsJson = SettingsDefaults.Json,
            StateVersion = 1,
            CreatedAt = Now.AddMinutes(-5)
        };
}
