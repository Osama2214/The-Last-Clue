using LastClue.Application.Domain;
using LastClue.Application.Settings;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Resolves a player's rank from stored definitions. The highest threshold the total reaches wins,
/// and the lowest configured rank covers negative totals.
/// </summary>
public static class RankService
{
    /// <summary>
    /// Returns the rank for <paramref name="totalPoints"/> from stored definitions, or <c>null</c>
    /// when no definition exists. The definitions are sorted defensively so a caller cannot rely
    /// on database ordering.
    /// </summary>
    public static RankDefinition? GetRank(long totalPoints, IReadOnlyList<RankDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (definitions.Count == 0)
            return null;

        var ordered = definitions
            .OrderBy(definition => definition.MinPoints)
            .ThenBy(definition => definition.Code, StringComparer.Ordinal)
            .ToArray();

        var rank = ordered[0];
        foreach (var candidate in ordered)
        {
            if (totalPoints < candidate.MinPoints)
                break;
            rank = candidate;
        }

        return rank;
    }

    /// <summary>Returns the rank from the settings frozen into a game.</summary>
    public static RankSetting GetRank(long totalPoints, GameSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.RankFor(totalPoints);
    }
}
