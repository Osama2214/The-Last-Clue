using System.Globalization;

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
    bool IsMe);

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
    IReadOnlyList<ResultPlayerViewModel> Players)
{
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

    public static string DescribeEvent(string eventKey)
    {
        if (string.Equals(eventKey, "criminal-win", StringComparison.Ordinal))
            return "Criminal win";

        if (eventKey.StartsWith("arrest-r", StringComparison.Ordinal))
        {
            var parts = eventKey.Split('-');
            if (parts.Length == 3)
            {
                var round = parts[1].StartsWith('r') ? parts[1][1..] : parts[1];
                return parts[2] == "criminal"
                    ? "Round " + round + " catch"
                    : "Round " + round + " wrong arrest";
            }
        }

        return eventKey;
    }
}
