using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Settings;

namespace LastClue.Application.Progression;

/// <summary>A player's record across completed games only.</summary>
public sealed record PlayerRecord(int CompletedGames, int DetectiveWins, int CriminalWins);

/// <summary>Pure rank and achievement rules.</summary>
public static class ProgressionRules
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The highest rank whose minimum is reached; the lowest rank also covers negative totals.</summary>
    public static RankDefinition RankFor(long totalPoints, IReadOnlyCollection<RankDefinition> ranks)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        if (ranks.Count == 0)
            throw new ArgumentException("At least one rank is required.", nameof(ranks));

        var ordered = ranks.OrderBy(rank => rank.MinPoints).ToList();
        return ordered.LastOrDefault(rank => rank.MinPoints <= totalPoints) ?? ordered[0];
    }

    /// <summary>Reads stored criteria JSON, for example {"metric":"detectiveWins","minimum":1}.</summary>
    public static AchievementCriteria ParseCriteria(string criteriaJson) =>
        JsonSerializer.Deserialize<AchievementCriteria>(criteriaJson, Json)
        ?? throw new FormatException("Achievement criteria are empty.");

    /// <summary>Whether the record meets the criteria. Unknown metrics are never met.</summary>
    public static bool IsMet(AchievementCriteria criteria, PlayerRecord record)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(record);

        int? value = criteria.Metric switch
        {
            "completedGames" => record.CompletedGames,
            "detectiveWins" => record.DetectiveWins,
            "criminalWins" => record.CriminalWins,
            _ => null
        };
        return value is not null && value >= criteria.Minimum;
    }
}
