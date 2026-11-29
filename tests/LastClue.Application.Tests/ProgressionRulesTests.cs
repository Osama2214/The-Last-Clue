using LastClue.Application.Domain;
using LastClue.Application.Progression;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class ProgressionRulesTests
{
    private static readonly RankDefinition[] Ranks =
    [
        new() { Code = "investigator", MinPoints = 50 },
        new() { Code = "trainee", MinPoints = 0 },
        new() { Code = "expert", MinPoints = 300 },
        new() { Code = "senior-investigator", MinPoints = 150 }
    ];

    [Theory]
    [InlineData(-21, "trainee")]
    [InlineData(0, "trainee")]
    [InlineData(49, "trainee")]
    [InlineData(50, "investigator")]
    [InlineData(149, "investigator")]
    [InlineData(150, "senior-investigator")]
    [InlineData(300, "expert")]
    [InlineData(10_000, "expert")]
    public void Rank_is_the_highest_reached_and_the_lowest_covers_negative_totals(long total, string expected)
        => Assert.Equal(expected, ProgressionRules.RankFor(total, Ranks).Code);

    [Fact]
    public void Rank_needs_at_least_one_definition()
        => Assert.Throws<ArgumentException>(() => ProgressionRules.RankFor(10, []));

    [Theory]
    [InlineData("completedGames", 1, true)]
    [InlineData("completedGames", 4, false)]
    [InlineData("detectiveWins", 2, true)]
    [InlineData("detectiveWins", 3, false)]
    [InlineData("criminalWins", 1, false)]
    [InlineData("unknownMetric", 0, false)]
    public void Criteria_compare_the_named_metric_with_its_minimum(string metric, int minimum, bool expected)
        => Assert.Equal(expected,
            ProgressionRules.IsMet(new AchievementCriteria(metric, minimum), new PlayerRecord(3, 2, 0)));

    [Fact]
    public void Stored_criteria_json_parses_into_criteria()
    {
        var criteria = ProgressionRules.ParseCriteria("""{"metric":"criminalWins","minimum":1}""");

        Assert.Equal(new AchievementCriteria("criminalWins", 1), criteria);
    }
}
