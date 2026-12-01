using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;

namespace LastClue.Application.Tests;

public sealed class GameActionRulesTests
{
    [Theory]
    [InlineData("  A trimmed statement  ", "A trimmed statement")]
    [InlineData("\tQuestion?\n", "Question?")]
    public void Text_is_trimmed_before_it_is_stored(string input, string expected)
    {
        Assert.Equal(expected, GameActionRules.RequireText(input, 100, "Text"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_text_is_rejected(string? input)
    {
        Assert.Throws<ValidationException>(() => GameActionRules.RequireText(input, 100, "Text"));
    }

    [Fact]
    public void Over_limit_text_is_rejected()
    {
        Assert.Throws<ValidationException>(() =>
            GameActionRules.RequireText(new string('x', 101), 100, "Text"));
    }

    [Theory]
    [InlineData("Briefing", Phase.Briefing)]
    [InlineData("Statements", Phase.Statements)]
    [InlineData("Questioning", Phase.Questioning)]
    [InlineData("ClueRelease", Phase.ClueRelease)]
    [InlineData("Accusation", Phase.Accusation)]
    [InlineData("questioning", Phase.Questioning)]
    public void Phase_names_are_parsed_case_insensitively(string input, Phase expected)
    {
        Assert.Equal(expected, GameActionRules.ParsePhase(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Voting")]
    [InlineData("99")]
    public void Unknown_phase_names_are_invalid(string? input)
    {
        Assert.Throws<ValidationException>(() => GameActionRules.ParsePhase(input));
    }
}
