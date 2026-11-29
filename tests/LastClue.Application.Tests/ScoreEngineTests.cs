using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class ScoreEngineTests
{
    private static readonly Guid GameId = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly GameSettings Defaults = SettingsValidator.Parse(SettingsDefaults.Json);

    [Fact]
    public void Criminal_arrest_in_round_one_adds_the_early_bonus_and_the_active_innocent_reward()
    {
        var players = Roster();

        var rows = ScoreEngine.Calculate(
            GameId,
            players,
            new ScoreEvent(ScoreEventKind.CriminalArrested, 1),
            Defaults);

        Assert.Equal(15, Total(rows, "det-1"));
        Assert.Equal(15, Total(rows, "det-2"));
        Assert.Equal(-5, Total(rows, "crim-1"));
        Assert.Equal(3, Total(rows, "inn-1"));
        Assert.Equal(3, Total(rows, "inn-2"));
        Assert.Equal(5, rows.Count);
        Assert.All(rows, row => Assert.Equal("arrest-r1-criminal", row.EventKey));
    }

    [Fact]
    public void Criminal_arrest_in_round_three_has_no_early_bonus()
    {
        var rows = ScoreEngine.Calculate(
            GameId,
            Roster(),
            new ScoreEvent(ScoreEventKind.CriminalArrested, 3),
            Defaults);

        Assert.Equal(10, Total(rows, "det-1"));
        Assert.Equal(10, Total(rows, "det-2"));
        Assert.Equal(-5, Total(rows, "crim-1"));
        Assert.Equal(3, Total(rows, "inn-1"));
    }

    [Fact]
    public void Innocent_arrest_scores_every_affected_player_and_nothing_for_the_others()
    {
        var rows = ScoreEngine.Calculate(
            GameId,
            Roster(),
            new ScoreEvent(ScoreEventKind.InnocentArrested, 1, "inn-1"),
            Defaults);

        Assert.Equal(-8, Total(rows, "det-1"));
        Assert.Equal(-8, Total(rows, "det-2"));
        Assert.Equal(10, Total(rows, "crim-1"));
        Assert.Equal(-5, Total(rows, "inn-1"));
        Assert.Equal(0, Total(rows, "inn-2"));
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal("arrest-r1-innocent", row.EventKey));
    }

    [Fact]
    public void Arrested_or_departed_innocents_do_not_receive_the_catch_bonus()
    {
        var players = new[]
        {
            Player("det-1", GameRole.Detective),
            Player("crim-1", GameRole.Criminal),
            Player("inn-1", GameRole.Innocent, arrested: true),
            Player("inn-2", GameRole.Innocent, departedAt: Now)
        };

        var rows = ScoreEngine.Calculate(
            GameId,
            players,
            new ScoreEvent(ScoreEventKind.CriminalArrested, 2),
            Defaults);

        Assert.Equal(15, Total(rows, "det-1"));
        Assert.Equal(-5, Total(rows, "crim-1"));
        Assert.Equal(0, Total(rows, "inn-1"));
        Assert.Equal(0, Total(rows, "inn-2"));
    }

    [Fact]
    public void Criminal_win_scores_detectives_and_the_criminal_only()
    {
        var rows = ScoreEngine.Calculate(
            GameId,
            Roster(),
            new ScoreEvent(ScoreEventKind.CriminalWins, 3),
            Defaults);

        Assert.Equal(-5, Total(rows, "det-1"));
        Assert.Equal(-5, Total(rows, "det-2"));
        Assert.Equal(15, Total(rows, "crim-1"));
        Assert.Equal(0, Total(rows, "inn-1"));
        Assert.Equal(0, Total(rows, "inn-2"));
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.Equal(ScoreEventKeys.CriminalWin, row.EventKey));
    }

    [Fact]
    public void Cancellation_produces_no_score_rows()
    {
        var rows = ScoreEngine.Calculate(
            GameId,
            Roster(),
            new ScoreEvent(ScoreEventKind.Cancelled, 1),
            Defaults);

        Assert.Empty(rows);
    }

    [Fact]
    public void Every_number_comes_from_the_frozen_settings()
    {
        var settings = Defaults with
        {
            Scoring = new ScoringSettings(100, 50, -1, 7, -3, 4, -2, -6, 9)
        };

        var catchRows = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.CriminalArrested, 1), settings);
        Assert.Equal(150, Total(catchRows, "det-1"));
        Assert.Equal(-1, Total(catchRows, "crim-1"));
        Assert.Equal(7, Total(catchRows, "inn-1"));

        var wrongArrest = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.InnocentArrested, 1, "inn-1"), settings);
        Assert.Equal(-3, Total(wrongArrest, "det-1"));
        Assert.Equal(4, Total(wrongArrest, "crim-1"));
        Assert.Equal(-2, Total(wrongArrest, "inn-1"));

        var criminalWin = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.CriminalWins, 3), settings);
        Assert.Equal(-6, Total(criminalWin, "det-1"));
        Assert.Equal(9, Total(criminalWin, "crim-1"));
    }

    [Fact]
    public void Document_example_one_wrong_arrest_then_a_round_two_catch_gives_each_detective_seven()
    {
        var wrongArrest = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.InnocentArrested, 1, "inn-1"), Defaults);
        var catchRows = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.CriminalArrested, 2), Defaults);

        var detective = Total(wrongArrest, "det-1") + Total(catchRows, "det-1");
        var criminal = Total(wrongArrest, "crim-1") + Total(catchRows, "crim-1");

        Assert.Equal(7, detective);
        Assert.Equal(5, criminal);
    }

    [Fact]
    public void Document_example_two_wrong_arrests_then_criminal_victory_gives_minus_21_and_35()
    {
        var first = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.InnocentArrested, 1, "inn-1"), Defaults);
        var second = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.InnocentArrested, 2, "inn-2"), Defaults);
        var criminalWin = ScoreEngine.Calculate(
            GameId, Roster(), new ScoreEvent(ScoreEventKind.CriminalWins, 2), Defaults);

        var detective = Total(first, "det-1") + Total(second, "det-1") + Total(criminalWin, "det-1");
        var criminal = Total(first, "crim-1") + Total(second, "crim-1") + Total(criminalWin, "crim-1");

        Assert.Equal(-21, detective);
        Assert.Equal(35, criminal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void An_arrest_outside_the_three_rounds_is_rejected(byte round)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScoreEngine.Calculate(
                GameId, Roster(), new ScoreEvent(ScoreEventKind.CriminalArrested, round), Defaults));
    }

    [Fact]
    public void An_innocent_arrest_requires_the_arrested_user()
    {
        Assert.Throws<ArgumentException>(() =>
            ScoreEngine.Calculate(
                GameId, Roster(), new ScoreEvent(ScoreEventKind.InnocentArrested, 1), Defaults));
    }

    [Theory]
    [InlineData(ScoreEventKind.CriminalArrested, 2, "arrest-r2-criminal")]
    [InlineData(ScoreEventKind.InnocentArrested, 3, "arrest-r3-innocent")]
    [InlineData(ScoreEventKind.CriminalWins, 3, "criminal-win")]
    public void Score_event_keys_are_stable(ScoreEventKind kind, byte round, string expected)
    {
        Assert.Equal(expected, ScoreEventKeys.For(kind, round));
    }

    private static IReadOnlyList<GamePlayer> Roster() =>
    [
        Player("det-1", GameRole.Detective),
        Player("det-2", GameRole.Detective),
        Player("inn-1", GameRole.Innocent),
        Player("inn-2", GameRole.Innocent),
        Player("crim-1", GameRole.Criminal)
    ];

    private static GamePlayer Player(
        string userId,
        GameRole role,
        bool arrested = false,
        DateTime? departedAt = null) => new()
    {
        GameId = GameId,
        UserId = userId,
        Role = role,
        CharacterKey = role == GameRole.Detective ? null : "character-" + userId,
        PrivateScript = "script",
        IsActive = true,
        IsArrested = arrested,
        DepartedAt = departedAt
    };

    private static int Total(IReadOnlyList<PendingScoreEvent> rows, string userId) =>
        rows.Where(row => string.Equals(row.UserId, userId, StringComparison.Ordinal)).Sum(row => row.Delta);
}
