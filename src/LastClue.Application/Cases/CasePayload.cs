namespace LastClue.Application.Cases;

/// <summary>One suspect character in a case. Character keys are stable across every variant of a family.</summary>
public sealed record CaseCharacter(string Key, string Name, string RoleDescription);

/// <summary>One entry of the hidden minute-by-minute timeline.</summary>
public sealed record CaseTimelineEntry(string Time, string Event);

/// <summary>
/// One clue. The audience is <c>Public</c>, <c>Detectives</c> or <c>Character</c>;
/// <see cref="CharacterKey"/> is required only for a <c>Character</c> audience.
/// </summary>
public sealed record CaseClue(
    string Key,
    int Round,
    string Audience,
    string Body,
    string? CharacterKey = null);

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
    List<CaseClue> Clues);
