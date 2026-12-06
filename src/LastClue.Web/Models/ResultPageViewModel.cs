using System.Globalization;
using LastClue.Application.GameState;

namespace LastClue.Web.Models;

/// <summary>One score row shown in the result breakdown.</summary>
public sealed record ResultScoreEntryViewModel(string EventKey, string Description, int Delta);

/// <summary>One player row of the result screen.</summary>
public sealed record ResultPlayerViewModel(
    string UserId,
    string Name,
    string Role,
    string? CharacterKey,
    int Total,
    IReadOnlyList<ResultScoreEntryViewModel> Entries,
    bool IsMe,
    string? AvatarSeed = null,
    string? CharacterName = null,
    string? CharacterRole = null)
{
    /// <summary>The character as the case names it, or its key when the case has no name.</summary>
    public string? CharacterLabel => CharacterName ?? CharacterKey;
}

/// <summary>
/// One closing award: an English text key for the title and one for the line (with {0}), the
/// player it goes to and a small line-art icon.
/// </summary>
public sealed record ResultAwardViewModel(string Key, string Title, string Line, object? Value, string UserId, string Icon);

/// <summary>
/// The server-rendered result screen model. It carries only the authorized terminal result: the
/// solution for a completed game, or the safe reason and zero score effect for a cancelled one.
/// </summary>
public sealed record ResultPageViewModel(
    Guid GameId,
    Guid RoomId,
    string Status,
    string? Outcome,
    string OutcomeText,
    string? Solution,
    string? CancellationReason,
    DateTime? CompletedAt,
    string? MyUserId,
    int MyTotal,
    IReadOnlyList<ResultPlayerViewModel> Players,
    IReadOnlyList<TimelineEntryDto>? Timeline = null,
    IReadOnlyList<RevealedClueDto>? Clues = null,
    IReadOnlyList<ResultAwardViewModel>? Awards = null,
    LastClue.Application.Progress.GameProgressDto? Progress = null)
{
    /// <summary>The criminal's row, revealed once the case is closed.</summary>
    public ResultPlayerViewModel? Criminal => Players.FirstOrDefault(player => player.Role == "Criminal");

    /// <summary>
    /// The closing awards, from what each player did: who named the criminal first, who fooled
    /// everyone, who was never questioned, who faced the most questions, who wrote the most and the
    /// least, and who was arrested by mistake. Each award goes to one player; ties go to the first.
    /// </summary>
    public static IReadOnlyList<ResultAwardViewModel> BuildAwards(
        IReadOnlyList<ResultPlayerViewModel> players, IReadOnlyList<PlayerStatsDto>? stats, string? outcome)
    {
        if (stats is null || stats.Count == 0) return [];
        var byId = stats.ToDictionary(stat => stat.UserId, StringComparer.Ordinal);
        var awards = new List<ResultAwardViewModel>();
        PlayerStatsDto? Stat(ResultPlayerViewModel player) => byId.GetValueOrDefault(player.UserId);

        var sharpest = players
            .Where(player => player.Role == "Detective" && Stat(player)?.VotedCriminalRound is not null)
            .OrderBy(player => Stat(player)!.VotedCriminalRound)
            .FirstOrDefault();
        if (sharpest is not null)
            awards.Add(new("sharpest", "Sharpest Mind", "Named the criminal in round {0}.", Stat(sharpest)!.VotedCriminalRound, sharpest.UserId, "eye"));

        var criminal = players.FirstOrDefault(player => player.Role == "Criminal");
        if (criminal is not null && outcome == "CriminalWin")
            awards.Add(new("deception", "Perfect Deception", "Fooled everyone to the very end.", null, criminal.UserId, "mask"));
        if (criminal is not null && Stat(criminal) is { QuestionsReceived: 0 })
            awards.Add(new("untouchable", "The Untouchable", "Not a single question came their way.", null, criminal.UserId, "shield"));

        var wronged = players.FirstOrDefault(player => player.Role == "Innocent" && Stat(player)?.WasArrested == true);
        if (wronged is not null)
            awards.Add(new("wronged", "Wrongly Accused", "Arrested, then cleared.", null, wronged.UserId, "cuffs"));

        var spotlight = players
            .Where(player => player.Role != "Detective" && (Stat(player)?.QuestionsReceived ?? 0) >= 2)
            .OrderByDescending(player => Stat(player)!.QuestionsReceived)
            .FirstOrDefault();
        if (spotlight is not null)
            awards.Add(new("spotlight", "In the Spotlight", "Faced {0} questions.", Stat(spotlight)!.QuestionsReceived, spotlight.UserId, "lamp"));

        var talkers = players.Where(player => (Stat(player)?.Words ?? 0) > 0).ToArray();
        var storyteller = talkers.OrderByDescending(player => Stat(player)!.Words).FirstOrDefault();
        if (storyteller is not null)
            awards.Add(new("storyteller", "The Storyteller", "Wrote {0} words.", Stat(storyteller)!.Words, storyteller.UserId, "pen"));
        var silent = talkers.Where(player => player.Role != "Detective").OrderBy(player => Stat(player)!.Words).FirstOrDefault();
        if (silent is not null && silent.UserId != storyteller?.UserId)
            awards.Add(new("silent", "The Silent Type", "Said only {0} words.", Stat(silent)!.Words, silent.UserId, "hush"));

        return awards;
    }

    public bool IsCompleted => Status == "Completed";

    public bool IsCancelled => Status == "Cancelled";

    public static string FormatDelta(int delta) =>
        delta > 0 ? "+" + delta.ToString(CultureInfo.InvariantCulture) : delta.ToString(CultureInfo.InvariantCulture);

    public static string DescribeOutcome(string? outcome) => outcome switch
    {
        "DetectivesWin" => "Detectives win",
        "CriminalWin" => "Criminal wins",
        _ => "Game over"
    };

    public static string DescribeEvent(string eventKey) =>
        DescribeEvent(eventKey, (format, args) => string.Format(CultureInfo.InvariantCulture, format, args));

    /// <summary>Describes a score event through <paramref name="text"/>, which formats an English text key.</summary>
    public static string DescribeEvent(string eventKey, Func<string, object[], string> text)
    {
        if (string.Equals(eventKey, "criminal-win", StringComparison.Ordinal))
            return text("Criminal win", []);

        if (eventKey.StartsWith("arrest-r", StringComparison.Ordinal))
        {
            var parts = eventKey.Split('-');
            if (parts.Length == 3)
            {
                var round = parts[1].StartsWith('r') ? parts[1][1..] : parts[1];
                return parts[2] == "criminal"
                    ? text("Round {0} catch", [round])
                    : text("Round {0} wrong arrest", [round]);
            }
        }

        return eventKey;
    }
}
