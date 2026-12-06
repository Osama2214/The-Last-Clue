using System.Text.Json;
using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>One line said in a trial: the accused's defense or another player's note.</summary>
public sealed record TrialNote(string AuthorId, string Text, bool IsDefense, DateTime At);

/// <summary>One player's ballot.</summary>
public sealed record TrialBallot(string VoterId, bool Guilty, DateTime At);

/// <summary>Pure trial rules: who may speak, who may vote, and how the votes decide.</summary>
public static class TrialRules
{
    public const int DiscussionSeconds = 45;
    public const int VotingSeconds = 25;
    /// <summary>How long the board shows the verdict before the round moves on.</summary>
    public const int VerdictSeconds = 10;
    public const int MaximumEvidence = 3;
    public const int ReasonMaxLength = 200;
    public const int NoteMaxLength = 200;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<string> Evidence(AccusationTrial trial) => Read<string>(trial.EvidenceJson);
    public static IReadOnlyList<TrialNote> Notes(AccusationTrial trial) => Read<TrialNote>(trial.NotesJson);
    public static IReadOnlyList<TrialBallot> Ballots(AccusationTrial trial) => Read<TrialBallot>(trial.BallotsJson);

    public static string Write<T>(IEnumerable<T> items) => JsonSerializer.Serialize(items.ToArray(), JsonOptions);

    public static IReadOnlyList<T> Read<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<T[]>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool InPlay(GamePlayer player) =>
        player.IsActive && !player.IsArrested && player.DepartedAt is null;

    /// <summary>Everyone still in play except the accused and the detectives (whose accusation is their vote).</summary>
    public static IReadOnlyList<GamePlayer> Voters(Game game, AccusationTrial trial) =>
        game.Players
            .Where(player => InPlay(player)
                && player.Role != GameRole.Detective
                && !string.Equals(player.UserId, trial.TargetId, StringComparison.Ordinal))
            .ToArray();

    /// <summary>The detectives still in play: each counts as one guilty vote.</summary>
    public static int DetectiveVotes(Game game) =>
        game.Players.Count(player => InPlay(player) && player.Role == GameRole.Detective);

    /// <summary>
    /// Counts the verdict. Every detective in play is a guilty vote; a voter who did not vote
    /// is not counted. The majority decides; a tie keeps the detectives' call (guilty).
    /// </summary>
    public static (bool Guilty, int GuiltyVotes, int InnocentVotes) Tally(Game game, AccusationTrial trial)
    {
        var voters = Voters(game, trial).Select(player => player.UserId).ToHashSet(StringComparer.Ordinal);
        var ballots = Ballots(trial).Where(ballot => voters.Contains(ballot.VoterId)).ToArray();
        var guilty = DetectiveVotes(game) + ballots.Count(ballot => ballot.Guilty);
        var innocent = ballots.Count(ballot => !ballot.Guilty);
        return (guilty >= innocent, guilty, innocent);
    }
}
