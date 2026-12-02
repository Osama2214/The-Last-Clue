using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class AchievementCriteriaParserTests
{
    [Theory]
    [InlineData("completedGames", 1)]
    [InlineData("detectiveWins", 2)]
    [InlineData("criminalWins", 3)]
    public void The_stored_shape_is_parsed(string metric, int minimum)
    {
        var json = SettingsValidator.SerializeCriteria(new AchievementCriteria(metric, minimum));

        var criteria = AchievementCriteriaParser.Parse(json);

        Assert.Equal(metric, criteria.Metric);
        Assert.Equal(minimum, criteria.Minimum);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_criteria_are_rejected(string? json)
    {
        Assert.Throws<ValidationException>(() => AchievementCriteriaParser.Parse(json));
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("{\"metric\":\"completedGames\"}")]
    [InlineData("{\"metric\":\"unknown\",\"minimum\":1}")]
    [InlineData("{\"metric\":\"completedGames\",\"minimum\":0}")]
    [InlineData("{\"metric\":\"completedGames\",\"minimum\":1,\"extra\":true}")]
    public void Invalid_criteria_are_rejected(string json)
    {
        Assert.Throws<ValidationException>(() => AchievementCriteriaParser.Parse(json));
    }
}
