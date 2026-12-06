using LastClue.Application.Cases;
using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>The investigation move kinds, as stored.</summary>
public static class InvestigationKinds
{
    public const string Examine = "examine";
    public const string Link = "link";
    public const string Timeline = "timeline";
    public const string Doubt = "doubt";
    public const string Tip = "tip";
    public const string AbilityPrefix = "ability-";

    public static readonly IReadOnlyList<string> Detective = [Examine, Link, Timeline];

    public static string Ability(string abilityKind) => AbilityPrefix + abilityKind;
}

/// <summary>
/// The limits and lookups of the investigation layer. Detectives get a few moves each round;
/// the criminal one doubt and one anonymous tip a game; every suspect one use of their
/// character's ability. A doubted clue cannot back an accusation until a detective examines it.
/// </summary>
public static class InvestigationRules
{
    public const int DetectiveMovesPerRound = 2;
    public const int TipMaxLength = 140;

    public static IEnumerable<GameInvestigation> By(Game game, string userId) =>
        game.Investigations.Where(move => string.Equals(move.ActorId, userId, StringComparison.Ordinal));

    /// <summary>The moves a detective gets this round: one fewer after a blackout.</summary>
    public static int DetectiveMovesThisRound(Game game) =>
        DetectiveMovesPerRound - (IncidentRules.BlackoutThisRound(game) ? 1 : 0);

    public static int DetectiveMovesLeft(Game game, string userId) =>
        Math.Max(0, DetectiveMovesThisRound(game) - By(game, userId).Count(move =>
            move.Round == game.Round && InvestigationKinds.Detective.Contains(move.Kind)));

    public static bool Used(Game game, string userId, string kind) =>
        By(game, userId).Any(move => move.Kind == kind);

    public static bool AbilityUsed(Game game, string userId) =>
        By(game, userId).Any(move => move.Kind.StartsWith(InvestigationKinds.AbilityPrefix, StringComparison.Ordinal));

    /// <summary>Clues a detective has examined. A verified clue cannot be doubted.</summary>
    public static IReadOnlySet<string> Examined(Game game) =>
        game.Investigations
            .Where(move => move.Kind == InvestigationKinds.Examine)
            .Select(move => move.Subject)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Clues under doubt: doubted and not examined by a detective since.</summary>
    public static IReadOnlySet<string> Disputed(Game game) =>
        game.Investigations
            .Where(move => move.Kind == InvestigationKinds.Doubt)
            .Where(doubt => !game.Investigations.Any(move => move.Kind == InvestigationKinds.Examine
                && move.Subject == doubt.Subject && move.At >= doubt.At))
            .Select(move => move.Subject)
            .ToHashSet(StringComparer.Ordinal);

    public static string LinkSubject(string first, string second) =>
        string.CompareOrdinal(first, second) <= 0 ? first + "|" + second : second + "|" + first;

    public static CaseContradiction? Contradiction(CasePayload? payload, string subject) =>
        payload?.Contradictions?.FirstOrDefault(entry =>
            entry.Clues is { Count: 2 } && LinkSubject(entry.Clues[0], entry.Clues[1]) == subject);

    public static CaseAbility? Ability(CasePayload? payload, string? characterKey) =>
        characterKey is null
            ? null
            : payload?.Characters?.FirstOrDefault(character => character.Key == characterKey)?.Ability;

    /// <summary>
    /// A timeline moment the record keeps unclear: one that names the criminal. Checking it
    /// says only that the record is unclear, never who was there.
    /// </summary>
    public static bool IsUnclear(CasePayload payload, CaseTimelineEntry entry)
    {
        var criminal = payload.Characters?.FirstOrDefault(character => character.Key == payload.CriminalKey)?.Name;
        return !string.IsNullOrWhiteSpace(criminal)
            && entry.Event.Contains(criminal, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The distinct times of the timeline, in order.</summary>
    public static IReadOnlyList<string> Times(CasePayload? payload) =>
        payload?.Timeline?.Select(entry => entry.Time).Distinct(StringComparer.Ordinal).ToArray() ?? [];

    /// <summary>What the record says at a time: the clear entries, or null when all of it is unclear.</summary>
    public static IReadOnlyList<string>? TimelineAt(CasePayload payload, string time)
    {
        var entries = payload.Timeline.Where(entry => entry.Time == time).ToArray();
        if (entries.Length == 0 || entries.Any(entry => IsUnclear(payload, entry))) return null;
        return entries.Select(entry => entry.Event).ToArray();
    }
}
