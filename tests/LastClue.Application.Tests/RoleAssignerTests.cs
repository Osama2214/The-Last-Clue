using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.GameState;

namespace LastClue.Application.Tests;

public sealed class RoleAssignerTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Every_supported_size_gets_the_correct_role_counts(int playerCount)
    {
        var payload = Payload(playerCount);
        var members = Enumerable.Range(1, playerCount).Select(index => "user-" + index).ToArray();

        var assignments = RoleAssigner.Assign(members, payload, new FixedRandom(0));

        Assert.Equal(playerCount, assignments.Count);
        Assert.Equal(CaseRules.DetectiveCount(playerCount),
            assignments.Count(assignment => assignment.Role == GameRole.Detective));
        Assert.Equal(1, assignments.Count(assignment => assignment.Role == GameRole.Criminal));
        Assert.Equal(playerCount - CaseRules.DetectiveCount(playerCount) - 1,
            assignments.Count(assignment => assignment.Role == GameRole.Innocent));

        var suspects = assignments.Where(assignment => assignment.Role != GameRole.Detective).ToArray();
        Assert.Equal(suspects.Length, suspects.Select(assignment => assignment.CharacterKey).Distinct().Count());
        Assert.All(suspects, assignment => Assert.False(string.IsNullOrWhiteSpace(assignment.PrivateScript)));
        Assert.All(assignments.Where(assignment => assignment.Role == GameRole.Detective), assignment =>
        {
            Assert.Null(assignment.CharacterKey);
            Assert.Equal(string.Empty, assignment.PrivateScript);
        });

        var criminal = Assert.Single(assignments, assignment => assignment.Role == GameRole.Criminal);
        Assert.Equal(payload.CriminalKey, criminal.CharacterKey);
    }

    [Fact]
    public void A_member_count_mismatch_is_rejected()
    {
        var payload = Payload(4);

        Assert.Throws<ArgumentException>(() =>
            RoleAssigner.Assign(["user-1", "user-2", "user-3"], payload, new FixedRandom(0)));
    }

    private static CasePayload Payload(int playerCount)
    {
        var suspectCount = CaseRules.SuspectCount(playerCount);
        var characters = Enumerable.Range(1, suspectCount)
            .Select(index => new CaseCharacter(
                index == 1 ? "criminal" : "suspect-" + index,
                "Suspect " + index,
                "Role " + index))
            .ToList();
        var scripts = characters.ToDictionary(
            character => character.Key,
            character => "Script for " + character.Key,
            StringComparer.Ordinal);

        return new CasePayload(
            "en",
            playerCount,
            "Briefing",
            characters,
            "criminal",
            scripts,
            [new CaseTimelineEntry("08:00", "Event")],
            "Solution",
            [new CaseClue("clue", 1, "Public", "Body")]);
    }

    private sealed class FixedRandom(int value) : IRandom
    {
        public int NextInt(int exclusiveUpperBound) => value % exclusiveUpperBound;
    }
}
