using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Scoring;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class ScoreEngineTests
{
    private static readonly Guid GameId = Guid.NewGuid();
    private static readonly ScoringSettings Scoring = DefaultScoring();

    // Six players: two detectives, one criminal, three innocents.
    private static List<GamePlayer> Players() =>
    [
        Player("d1", GameRole.Detective),
        Player("d2", GameRole.Detective),
        Player("c", GameRole.Criminal),
        Player("i1", GameRole.Innocent),
        Player("i2", GameRole.Innocent),
        Player("i3", GameRole.Innocent)
    ];

    [Theory]
    [InlineData(1, 15)]
    [InlineData(2, 15)]
    [InlineData(3, 10)]
    public void Criminal_arrested_rewards_detectives_with_an_early_bonus_in_rounds_one_and_two(int round, int detective)
    {
        var totals = Totals(ScoreEngine.Calculate(GameId, Players(), new CriminalArrested(round), Scoring));

        Assert.Equal(detective, totals["d1"]);
        Assert.Equal(detective, totals["d2"]);
        Assert.Equal(-5, totals["c"]);
        Assert.Equal(3, totals["i1"]);
        Assert.Equal(3, totals["i2"]);
        Assert.Equal(3, totals["i3"]);
    }

    [Fact]
    public void Arrested_or_departed_innocents_get_no_catch_bonus()
    {
        var players = Players();
        players.Single(p => p.UserId == "i1").IsArrested = true;
        players.Single(p => p.UserId == "i2").DepartedAt = DateTime.UtcNow;

        var totals = Totals(ScoreEngine.Calculate(GameId, players, new CriminalArrested(3), Scoring));

        Assert.False(totals.ContainsKey("i1"));
        Assert.False(totals.ContainsKey("i2"));
        Assert.Equal(3, totals["i3"]);
    }

    [Fact]
    public void Innocent_arrested_penalises_detectives_and_the_arrested_innocent_only()
    {
        var totals = Totals(ScoreEngine.Calculate(GameId, Players(), new InnocentArrested(1, "i2"), Scoring));

        Assert.Equal(-8, totals["d1"]);
        Assert.Equal(-8, totals["d2"]);
        Assert.Equal(10, totals["c"]);
        Assert.Equal(-5, totals["i2"]);
        Assert.False(totals.ContainsKey("i1"));
        Assert.False(totals.ContainsKey("i3"));
    }

    [Fact]
    public void Criminal_escaping_rewards_only_the_criminal()
    {
        var totals = Totals(ScoreEngine.Calculate(GameId, Players(), new CriminalEscaped(), Scoring));

        Assert.Equal(-5, totals["d1"]);
        Assert.Equal(-5, totals["d2"]);
        Assert.Equal(15, totals["c"]);
        Assert.Equal(3, totals.Count);
    }

    [Fact]
    public void Cancelled_game_scores_nothing()
        => Assert.Empty(ScoreEngine.Calculate(GameId, Players(), new GameCancelled(), Scoring));

    [Fact]
    public void Document_example_wrong_arrest_then_round_two_catch_gives_each_detective_seven()
    {
        var players = Players();
        var rows = ScoreEngine.Calculate(GameId, players, new InnocentArrested(1, "i1"), Scoring).ToList();
        players.Single(p => p.UserId == "i1").IsArrested = true;
        rows.AddRange(ScoreEngine.Calculate(GameId, players, new CriminalArrested(2), Scoring));

        var totals = Totals(rows);
        Assert.Equal(7, totals["d1"]);
        Assert.Equal(7, totals["d2"]);
    }

    [Fact]
    public void Document_example_two_wrong_arrests_then_criminal_win()
    {
        var rows = ScoreEngine.Calculate(GameId, Players(), new InnocentArrested(1, "i1"), Scoring)
            .Concat(ScoreEngine.Calculate(GameId, Players(), new InnocentArrested(2, "i2"), Scoring))
            .Concat(ScoreEngine.Calculate(GameId, Players(), new CriminalEscaped(), Scoring));

        var totals = Totals(rows);
        Assert.Equal(-21, totals["d1"]);
        Assert.Equal(-21, totals["d2"]);
        Assert.Equal(35, totals["c"]);
    }

    [Fact]
    public void Values_come_from_the_frozen_settings_not_constants()
    {
        var custom = Scoring with { DetectiveCatch = 1, DetectiveEarlyCatchBonus = 2, CriminalCaught = -3 };

        var totals = Totals(ScoreEngine.Calculate(GameId, Players(), new CriminalArrested(1), custom));

        Assert.Equal(3, totals["d1"]);
        Assert.Equal(-3, totals["c"]);
    }

    [Fact]
    public void Rows_carry_the_game_and_a_stable_event_key()
    {
        var rows = ScoreEngine.Calculate(GameId, Players(), new CriminalArrested(2), Scoring);

        Assert.All(rows, row =>
        {
            Assert.Equal(GameId, row.GameId);
            Assert.Equal("arrest-r2-criminal", row.EventKey);
            Assert.NotEqual(Guid.Empty, row.Id);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Rounds_outside_one_to_three_are_rejected(int round)
        => Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScoreEngine.Calculate(GameId, Players(), new CriminalArrested(round), Scoring));

    private static GamePlayer Player(string id, GameRole role) =>
        new() { GameId = GameId, UserId = id, Role = role, IsActive = true };

    private static Dictionary<string, int> Totals(IEnumerable<PendingScoreEvent> rows) =>
        rows.GroupBy(row => row.UserId).ToDictionary(group => group.Key, group => group.Sum(row => row.Delta));

    private static ScoringSettings DefaultScoring()
    {
        var settings = JsonSerializer.Deserialize<GameSettings>(SettingsDefaults.Json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return settings.Scoring;
    }
}
