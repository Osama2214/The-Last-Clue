using LastClue.Application.Gameplay;
using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Repositories;

internal sealed class AchievementRepository(AppDbContext database) : IAchievementRepository
{
    public async Task<IReadOnlyList<AchievementDefinition>> GetDefinitionsAsync(
        Guid settingsVersionId, CancellationToken cancellationToken)
    {
        return await database.AchievementDefinitions
            .AsNoTracking()
            .Where(definition => definition.SettingsVersionId == settingsVersionId)
            .OrderBy(definition => definition.Code)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PlayerAchievement>> GetPlayerAchievementsAsync(
        string userId, CancellationToken cancellationToken)
    {
        return await database.PlayerAchievements
            .AsNoTracking()
            .Where(achievement => achievement.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CompletedGameRoleRow>> GetCompletedGameHistoryAsync(
        IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)
    {
        return await (
            from game in database.Games.AsNoTracking()
            join player in database.GamePlayers.AsNoTracking() on game.Id equals player.GameId
            where game.Status == GameStatus.Completed && game.Outcome != null && userIds.Contains(player.UserId)
            select new CompletedGameRoleRow(
                player.UserId,
                game.Outcome!.Value,
                player.Role,
                game.AccusationsUsed,
                game.CompletedAt ?? game.CreatedAt,
                database.ScoreEntries
                    .Where(entry => entry.GameId == game.Id && entry.UserId == player.UserId)
                    .Sum(entry => (int?)entry.Delta) ?? 0,
                database.GameIncidents.Any(incident => incident.GameId == game.Id && incident.Kind == "blackout"),
                database.GameInvestigations.Any(move => move.GameId == game.Id && move.ActorId == player.UserId
                    && move.Kind == InvestigationKinds.Tip),
                database.GameInvestigations.Count(move => move.GameId == game.Id && move.ActorId == player.UserId
                    && move.Kind == InvestigationKinds.Link && move.Found),
                database.GameInvestigations.Any(move => move.GameId == game.Id && move.ActorId == player.UserId
                    && move.Kind.StartsWith("ability-")))
        ).ToListAsync(cancellationToken);
    }

    public void AddAchievement(PlayerAchievement achievement) =>
        database.PlayerAchievements.Add(achievement);
}
