namespace LastClue.Application.Cases;

/// <summary>
/// A character's once-per-game ability. <see cref="Kind"/> is one the engine knows
/// (<see cref="CaseAbilityKinds"/>); <see cref="Name"/> is the case's own name for it.
/// </summary>
public sealed record CaseAbility(string Kind, string Name);

/// <summary>The ability kinds the engine can run.</summary>
public static class CaseAbilityKinds
{
    /// <summary>Privately read the hidden detail of one released clue.</summary>
    public const string Examine = "examine";

    /// <summary>Privately check one moment of the hidden timeline.</summary>
    public const string Timeline = "timeline";

    /// <summary>Put one of your own private clues on the table for everyone.</summary>
    public const string Testify = "testify";

    public static readonly IReadOnlyList<string> All = [Examine, Timeline, Testify];
}

/// <summary>One suspect character in a case. Character keys are stable across every variant of a family.</summary>
public sealed record CaseCharacter(string Key, string Name, string RoleDescription, CaseAbility? Ability = null);

/// <summary>One entry of the hidden minute-by-minute timeline.</summary>
public sealed record CaseTimelineEntry(string Time, string Event);

/// <summary>
/// One clue. The audience is <c>Public</c>, <c>Detectives</c> or <c>Character</c>;
/// <see cref="CharacterKey"/> is required only for a <c>Character</c> audience.
/// <see cref="Detail"/> is an optional hidden detail a closer look reveals.
/// </summary>
public sealed record CaseClue(
    string Key,
    int Round,
    string Audience,
    string Body,
    string? CharacterKey = null,
    string? Detail = null);

/// <summary>Two clues that, read together, reveal something neither shows alone.</summary>
public sealed record CaseContradiction(List<string> Clues, string Reveal);

/// <summary>
/// A surprise the case can spring during play. <see cref="Kind"/> is one of
/// <see cref="CaseEventKinds"/>; <see cref="Round"/> is the round it belongs to.
/// </summary>
public sealed record CaseEvent(string Key, string Kind, int Round, string Text);

/// <summary>The random event kinds the engine can run.</summary>
public static class CaseEventKinds
{
    /// <summary>The lights go out: the detectives lose one investigation move this round.</summary>
    public const string Blackout = "blackout";

    /// <summary>A new witness speaks to the whole table.</summary>
    public const string Witness = "witness";

    /// <summary>An anonymous note reaches one player (never the criminal).</summary>
    public const string Message = "message";

    /// <summary>A surprise clue lands on the table for everyone.</summary>
    public const string Clue = "clue";

    public static readonly IReadOnlyList<string> All = [Blackout, Witness, Message, Clue];
}

/// <summary>
/// The complete case payload. <see cref="Scripts"/> is keyed by character key and holds
/// one private script per suspect; the criminal's script contains the truth and a cover story.
/// </summary>
public sealed record CasePayload(
    string Language,
    int PlayerCount,
    string Briefing,
    List<CaseCharacter> Characters,
    string CriminalKey,
    Dictionary<string, string> Scripts,
    List<CaseTimelineEntry> Timeline,
    string Solution,
    List<CaseClue> Clues,
    List<CaseContradiction>? Contradictions = null,
    List<CaseEvent>? Events = null);
