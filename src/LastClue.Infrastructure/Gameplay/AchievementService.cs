using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Awards achievements for a completed game from the definitions frozen into its settings version.
/// A cancelled game awards nothing, and the stable achievement code prevents a second award on a
/// retry or across settings versions.
/// </summary>
internal sealed class AchievementService(IAchievementRepository repository) : IAchievementService
{
    public async Task<int> EvaluateAsync(
        Game game,
        DateTime now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Status != GameStatus.Completed)
            return 0;

        var definitions = await repository.GetDefinitionsAsync(game.SettingsVersionId, cancellationToken);
        if (definitions.Count == 0)
            return 0;

        var userIds = game.Players
            .Select(player => player.UserId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var history = await repository.GetCompletedGameHistoryAsync(userIds, cancellationToken);
        var historyByUser = history
            .GroupBy(row => row.UserId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<CompletedGameRoleRow>)group.ToArray(), StringComparer.Ordinal);

        var awarded = 0;
        foreach (var player in game.Players)
        {
            var owned = (await repository.GetPlayerAchievementsAsync(player.UserId, cancellationToken))
                .Select(achievement => achievement.AchievementCode)
                .ToHashSet(StringComparer.Ordinal);
            if (!historyByUser.TryGetValue(player.UserId, out var rows))
                rows = Array.Empty<CompletedGameRoleRow>();

            foreach (var definition in definitions)
            {
                if (owned.Contains(definition.Code))
                    continue;

                var criteria = AchievementCriteriaParser.Parse(definition.CriteriaJson);
                var metric = criteria.Metric switch
                {
                    "completedGames" => rows.Count,
                    "detectiveWins" => rows.Count(row => row.Outcome == Outcome.DetectivesWin && row.Role == GameRole.Detective),
                    "criminalWins" => rows.Count(row => row.Outcome == Outcome.CriminalWin && row.Role == GameRole.Criminal),
                    _ => 0
                };
                if (metric < criteria.Minimum)
                    continue;

                repository.AddAchievement(new PlayerAchievement
                {
                    UserId = player.UserId,
                    AchievementCode = definition.Code,
                    DefinitionId = definition.Id,
                    GameId = game.Id,
                    AwardedAt = now
                });
                owned.Add(definition.Code);
                awarded++;
            }
        }

        return awarded;
    }
}
