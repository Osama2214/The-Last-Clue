using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

public sealed class RankServiceTests
{
    private static readonly Guid Version = Guid.NewGuid();

    [Theory]
    [InlineData(-100, "trainee")]
    [InlineData(-1, "trainee")]
    [InlineData(0, "trainee")]
    [InlineData(49, "trainee")]
    [InlineData(50, "investigator")]
    [InlineData(149, "investigator")]
    [InlineData(150, "senior-investigator")]
    [InlineData(300, "expert")]
    [InlineData(1_000_000, "expert")]
    public void The_highest_reached_threshold_wins_and_the_lowest_covers_negatives(long points, string expected)
    {
        var rank = RankService.GetRank(points, Definitions());

        Assert.NotNull(rank);
        Assert.Equal(expected, rank.Code);
    }

    [Fact]
    public void Definitions_are_sorted_before_the_lookup()
    {
        var unsorted = new[]
        {
            Definition("expert", 300),
            Definition("trainee", 0),
            Definition("investigator", 50)
        };

        Assert.Equal("investigator", RankService.GetRank(60, unsorted)!.Code);
    }

    [Fact]
    public void An_empty_definition_list_has_no_rank()
    {
        Assert.Null(RankService.GetRank(100, []));
    }

    [Fact]
    public void The_settings_overload_uses_the_frozen_rank_list()
    {
        var settings = SettingsValidator.Parse(SettingsDefaults.Json);

        Assert.Equal("trainee", RankService.GetRank(-10, settings).Code);
        Assert.Equal("investigator", RankService.GetRank(50, settings).Code);
    }

    private static IReadOnlyList<RankDefinition> Definitions() =>
    [
        Definition("trainee", 0),
        Definition("investigator", 50),
        Definition("senior-investigator", 150),
        Definition("expert", 300)
    ];

    private static RankDefinition Definition(string code, int minPoints) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        MinPoints = minPoints,
        SettingsVersionId = Version
    };
}
