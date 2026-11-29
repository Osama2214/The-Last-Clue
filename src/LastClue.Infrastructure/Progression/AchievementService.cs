using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Application.Progression;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Progression;

public sealed class AchievementService(AppDbContext database, TimeProvider clock) : IAchievementService
{
    public async Task<int> EvaluateAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        var game = await database.Games.AsNoTracking()
            .Where(candidate => candidate.Id == gameId)
            .Select(candidate => new { candidate.Status, candidate.SettingsVersionId })
            .SingleOrDefaultAsync(cancellationToken);
        if (game is null || game.Status != GameStatus.Completed)
            return 0;

        var definitions = await database.AchievementDefinitions.AsNoTracking()
            .Where(definition => definition.SettingsVersionId == game.SettingsVersionId)
            .ToListAsync(cancellationToken);
        if (definitions.Count == 0)
            return 0;

        var userIds = await database.GamePlayers.AsNoTracking()
            .Where(player => player.GameId == gameId)
            .Select(player => player.UserId)
            .ToListAsync(cancellationToken);

        // Records count completed games only, so cancelled games never contribute.
        var records = await (
                from player in database.GamePlayers.AsNoTracking()
                join played in database.Games.AsNoTracking() on player.GameId equals played.Id
                where userIds.Contains(player.UserId) && played.Status == GameStatus.Completed
                group new { player.Role, played.Outcome } by player.UserId into games
                select new
                {
                    UserId = games.Key,
                    Completed = games.Count(),
                    DetectiveWins = games.Count(g => g.Role == GameRole.Detective && g.Outcome == Outcome.DetectivesWin),
                    CriminalWins = games.Count(g => g.Role == GameRole.Criminal && g.Outcome == Outcome.CriminalWin)
                })
            .ToDictionaryAsync(record => record.UserId, cancellationToken);

        var owned = (await database.PlayerAchievements.AsNoTracking()
                .Where(award => userIds.Contains(award.UserId))
                .Select(award => new { award.UserId, award.AchievementCode })
                .ToListAsync(cancellationToken))
            .Select(award => (award.UserId, award.AchievementCode))
            .ToHashSet();

        var now = clock.GetUtcNow().UtcDateTime;
        var awarded = 0;
        foreach (var userId in userIds)
        {
            if (!records.TryGetValue(userId, out var stats))
                continue;
            var record = new PlayerRecord(stats.Completed, stats.DetectiveWins, stats.CriminalWins);

            foreach (var definition in definitions)
            {
                if (owned.Contains((userId, definition.Code))
                    || !ProgressionRules.IsMet(ProgressionRules.ParseCriteria(definition.CriteriaJson), record))
                    continue;

                database.PlayerAchievements.Add(new PlayerAchievement
                {
                    UserId = userId, AchievementCode = definition.Code, DefinitionId = definition.Id,
                    GameId = gameId, AwardedAt = now
                });
                owned.Add((userId, definition.Code));
                awarded++;
            }
        }

        if (awarded > 0)
            await database.SaveChangesAsync(cancellationToken);
        return awarded;
    }
}
