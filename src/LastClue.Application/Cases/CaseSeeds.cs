namespace LastClue.Application.Cases;

/// <summary>The starting point of one generated case: where, what, why and the trick behind it.</summary>
public sealed record CaseSeed(string Setting, string Crime, string Motive, string Twist);

/// <summary>
/// Random starting points for generated cases, so two games rarely get the same kind of story.
/// They are written in English; the model writes the case in the room's language.
/// </summary>
public static class CaseSeeds
{
    public static readonly IReadOnlyList<string> Settings =
    [
        "a night train crossing the desert",
        "a seaside hotel during a storm",
        "a private museum on the evening of a gala",
        "an old observatory on a mountain",
        "a perfume workshop in an old market",
        "a radio station during a live broadcast",
        "a river cruise boat on its last night",
        "a film set in an abandoned palace",
        "a jewellery auction house",
        "a desert research camp",
        "a family bakery before a wedding order",
        "a theatre on opening night",
        "a botanical greenhouse in winter",
        "a chess tournament in a grand hotel",
        "a lighthouse cut off by high tide",
        "a vintage car rally checkpoint",
        "a university archive the night before an exhibition",
        "a mountain cable-car station"
    ];

    public static readonly IReadOnlyList<string> Crimes =
    [
        "a priceless object was stolen from a locked room",
        "a rare document was swapped for a forgery",
        "someone sabotaged the main event so it failed in public",
        "a guest was poisoned but survived",
        "a safe was emptied while everyone had an alibi",
        "a prize-winning recipe or formula was stolen",
        "an important person vanished for an hour and came back hurt",
        "a recording was erased to hide what it showed",
        "blackmail letters were planted on an innocent person",
        "a fire was started to cover up a theft"
    ];

    public static readonly IReadOnlyList<string> Motives =
    [
        "an old debt nobody else knows about",
        "revenge for a stolen idea years ago",
        "protecting a family member's secret",
        "jealousy over a promotion",
        "a buyer who promised a fortune",
        "fear of a scandal coming out",
        "an inheritance that depends on the outcome",
        "to win back something that was once theirs",
        "to frame a rival",
        "a bet that went too far"
    ];

    public static readonly IReadOnlyList<string> Twists =
    [
        "a clock in the room was set wrong on purpose",
        "the object was taken earlier than everyone thinks",
        "two people swapped coats, keys or badges",
        "the witness saw a reflection, not the real person",
        "the crime was done from outside the room through a hidden way in",
        "the criminal reported the crime first to look helpful",
        "a sound everyone heard was a recording",
        "the criminal used someone else's routine as cover",
        "the 'victim' item was never in the room that night",
        "a small habit (left-handedness, an allergy, a limp) gives the criminal away",
        "a delivery or service visit hid the criminal's movements",
        "a power cut was planned to the minute"
    ];

    public static CaseSeed Pick(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return new CaseSeed(
            Settings[random.Next(Settings.Count)],
            Crimes[random.Next(Crimes.Count)],
            Motives[random.Next(Motives.Count)],
            Twists[random.Next(Twists.Count)]);
    }
}
