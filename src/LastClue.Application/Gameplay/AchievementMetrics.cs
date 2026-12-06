using LastClue.Application.Domain;
using LastClue.Application.Interfaces;

namespace LastClue.Application.Gameplay;

/// <summary>Measures one achievement metric over a player's completed games.</summary>
public static class AchievementMetrics
{
    /// <summary>Metrics of secret achievements: their name and goal stay hidden until earned.</summary>
    public static readonly string[] Secret = ["blackoutWins", "tipWins", "contradictionsFound", "abilityWins"];

    public static bool IsSecret(string? metric) => Secret.Contains(metric, StringComparer.Ordinal);

    public static long Measure(string metric, IReadOnlyList<CompletedGameRoleRow> rows) => metric switch
    {
        "completedGames" => rows.Count,
        "detectiveWins" => rows.Count(row => row.Role == GameRole.Detective && row.Outcome == Outcome.DetectivesWin),
        "criminalWins" => rows.Count(row => row.Role == GameRole.Criminal && row.Outcome == Outcome.CriminalWin),
        "innocentWins" => rows.Count(row => row.Role == GameRole.Innocent && row.Outcome == Outcome.DetectivesWin),
        "quickCatches" => rows.Count(row => row.Role != GameRole.Criminal && row.Outcome == Outcome.DetectivesWin && row.AccusationsUsed == 1),
        "narrowEscapes" => rows.Count(row => row.Role == GameRole.Criminal && row.Outcome == Outcome.CriminalWin && row.AccusationsUsed >= 2),
        "totalPoints" => rows.Sum(row => (long)row.Points),
        "winStreak" => LongestStreak(rows),
        "rolesWon" => rows.Where(row => row.Won).Select(row => row.Role).Distinct().Count(),
        "blackoutWins" => rows.Count(row => row.Won && row.HadBlackout),
        "tipWins" => rows.Count(row => row.Role == GameRole.Criminal && row.Won && row.UsedTip),
        "contradictionsFound" => rows.Sum(row => (long)row.ContradictionsFound),
        "abilityWins" => rows.Count(row => row.Won && row.UsedAbility),
        _ => 0
    };

    private static int LongestStreak(IReadOnlyList<CompletedGameRoleRow> rows)
    {
        int best = 0, current = 0;
        foreach (var row in rows.OrderBy(row => row.CompletedAt))
        {
            current = row.Won ? current + 1 : 0;
            best = Math.Max(best, current);
        }
        return best;
    }
}
