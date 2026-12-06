using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.Progress;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Progress;

/// <summary>
/// Gives each player their XP when a game is finalized, in the same transaction and after the
/// achievements, so the ones earned in this game count. A player who left before the end gets none.
/// </summary>
internal sealed class XpService(AppDbContext database)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task AwardAsync(Game game, DateTime now, CancellationToken cancellationToken = default)
    {
        if (game.Status != GameStatus.Completed || game.Outcome is not { } outcome)
            return;
        if (await database.PlayerXp.AnyAsync(row => row.GameId == game.Id, cancellationToken))
            return;

        var statements = await database.Statements.AsNoTracking()
            .Where(statement => statement.GameId == game.Id)
            .GroupBy(statement => statement.AuthorId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        var questions = await database.Questions.AsNoTracking()
            .Where(question => question.GameId == game.Id)
            .Select(question => new { question.DetectiveId, question.TargetId, Answered = question.AnswerText != null })
            .ToListAsync(cancellationToken);

        // The achievements this game awarded are still staged in the change tracker.
        var earned = database.PlayerAchievements.Local.Where(achievement => achievement.GameId == game.Id).ToList();
        var definitionIds = earned.Select(achievement => achievement.DefinitionId).Distinct().ToArray();
        var metricOf = (await database.AchievementDefinitions.AsNoTracking()
                .Where(definition => definitionIds.Contains(definition.Id))
                .Select(definition => new { definition.Id, definition.CriteriaJson })
                .ToListAsync(cancellationToken))
            .ToDictionary(definition => definition.Id, definition => AchievementCriteriaParser.Parse(definition.CriteriaJson).Metric);

        foreach (var player in game.Players.Where(player => player.DepartedAt is null))
        {
            var won = player.Role == GameRole.Criminal ? outcome == Outcome.CriminalWin : outcome == Outcome.DetectivesWin;
            var moves = game.Investigations.Where(move => move.ActorId == player.UserId).ToList();
            var mine = earned.Where(achievement => achievement.UserId == player.UserId).ToList();
            var secrets = mine.Count(achievement => AchievementMetrics.IsSecret(metricOf.GetValueOrDefault(achievement.DefinitionId)));
            var lines = XpRules.Calculate(new XpInput(
                won,
                statements.GetValueOrDefault(player.UserId),
                questions.Count(question => question.DetectiveId == player.UserId
                    || (question.TargetId == player.UserId && question.Answered)),
                moves.Count,
                moves.Count(move => move.Kind == InvestigationKinds.Link && move.Found),
                mine.Count - secrets,
                secrets));

            database.PlayerXp.Add(new PlayerXp
            {
                Id = Guid.NewGuid(),
                GameId = game.Id,
                UserId = player.UserId,
                Amount = lines.Sum(line => line.Amount),
                BreakdownJson = JsonSerializer.Serialize(lines, JsonOptions),
                AwardedAt = now
            });
        }
    }
}
