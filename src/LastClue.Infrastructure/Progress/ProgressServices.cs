using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Settings;
using LastClue.Application.Progress;
using LastClue.Infrastructure.Persistence;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Progress;

/// <summary>
/// Reads a player's own progress. Points only come from score entries of completed games, so a
/// cancelled game never changes a profile, or a history row.
/// </summary>
internal sealed class ProfileService(AppDbContext database, IAchievementRepository achievementData) : IProfileService
{
    public async Task<ProfileDto> GetMeAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var user = await database.Users.AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new { candidate.Id, candidate.DisplayName, candidate.AvatarSeed, candidate.TitleCode })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException();

        var total = await CompletedScores(database)
            .Where(entry => entry.UserId == userId)
            .SumAsync(entry => (long)entry.Delta, cancellationToken);

        var latestSettings = await database.SettingsVersions.AsNoTracking()
            .OrderByDescending(version => version.VersionNo)
            .Select(version => (Guid?)version.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var ranks = latestSettings is null
            ? []
            : await database.RankDefinitions.AsNoTracking()
                .Where(rank => rank.SettingsVersionId == latestSettings)
                .ToListAsync(cancellationToken);
        var rank = RankService.GetRank(total, ranks);

        var achievements = await (
            from earned in database.PlayerAchievements.AsNoTracking()
            join definition in database.AchievementDefinitions.AsNoTracking() on earned.DefinitionId equals definition.Id
            where earned.UserId == userId
            orderby earned.AwardedAt, earned.AchievementCode
            select new AchievementDto(earned.AchievementCode, definition.Name, earned.GameId, earned.AwardedAt)
        ).ToListAsync(cancellationToken);

        return new ProfileDto(
            user.Id,
            user.DisplayName,
            Initials.From(user.DisplayName),
            user.AvatarSeed,
            total,
            rank?.Code,
            rank?.Name,
            achievements,
            await ProgressionAsync(userId, user.TitleCode, achievements, cancellationToken));
    }

    private async Task<ProgressionDto> ProgressionAsync(
        string userId, string? titleCode, IReadOnlyList<AchievementDto> achievements, CancellationToken cancellationToken)
    {
        var xp = await XpOf(database, userId).SumAsync(row => (long)row.Amount, cancellationToken);
        var (level, start, next) = LevelCurve.Progress(xp);
        var codes = achievements.Select(achievement => achievement.Code).ToHashSet(StringComparer.Ordinal);
        var titles = PlayerTitles.All
            .Select(title => new TitleDto(title.Code, title.Name, title.IsUnlocked(level, codes), title.Level, title.AchievementCode))
            .ToArray();
        // A title that is no longer unlocked (an admin removed its achievement) is simply not shown.
        var chosen = titles.FirstOrDefault(title => title.Code == titleCode && title.Unlocked);
        return new ProgressionDto(xp, level, start, next, chosen?.Code, chosen?.Name, titles, AvatarUnlocks.Levels);
    }

    public async Task<GameProgressDto?> GetGameProgressAsync(
        Guid gameId, string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var award = await XpOf(database, userId)
            .Where(row => row.GameId == gameId)
            .Select(row => new { row.Amount, row.BreakdownJson, row.AwardedAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (award is null) return null;

        // XP up to and including this game, so an old result still shows the level it reached then.
        var after = await XpOf(database, userId)
            .Where(row => row.AwardedAt <= award.AwardedAt)
            .SumAsync(row => (long)row.Amount, cancellationToken);
        var before = after - award.Amount;
        var levelBefore = LevelCurve.LevelFor(before);
        var (levelAfter, start, next) = LevelCurve.Progress(after);

        var earned = await (
            from achievement in database.PlayerAchievements.AsNoTracking()
            join definition in database.AchievementDefinitions.AsNoTracking() on achievement.DefinitionId equals definition.Id
            where achievement.UserId == userId && achievement.GameId == gameId
            orderby achievement.AchievementCode
            select new { achievement.AchievementCode, definition.Name, definition.CriteriaJson }
        ).ToListAsync(cancellationToken);
        var achievements = earned
            .Select(item => new EarnedAchievementDto(item.AchievementCode, item.Name,
                AchievementMetrics.IsSecret(AchievementCriteriaParser.Parse(item.CriteriaJson).Metric)))
            .ToArray();
        var codes = achievements.Select(item => item.Code).ToHashSet(StringComparer.Ordinal);

        var titles = PlayerTitles.All
            .Where(title => title.Level is { } needed
                ? needed > levelBefore && needed <= levelAfter
                : title.AchievementCode is not null && codes.Contains(title.AchievementCode))
            .Select(title => new TitleDto(title.Code, title.Name, true, title.Level, title.AchievementCode))
            .ToArray();
        var avatars = AvatarUnlocks.Levels
            .Where(pair => pair.Value > levelBefore && pair.Value <= levelAfter)
            .OrderBy(pair => pair.Value)
            .Select(pair => pair.Key)
            .ToArray();

        var lines = JsonSerializer.Deserialize<XpLine[]>(award.BreakdownJson, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        return new GameProgressDto(award.Amount, lines, before, after, levelBefore, levelAfter, start, next,
            achievements, titles, avatars);
    }

    /// <summary>XP rows of completed games only, like the points.</summary>
    private static IQueryable<PlayerXp> XpOf(AppDbContext database, string userId) =>
        from row in database.PlayerXp.AsNoTracking()
        join game in database.Games.AsNoTracking() on row.GameId equals game.Id
        where row.UserId == userId && game.Status == GameStatus.Completed
        select row;

    public async Task<PagedResult<HistoryEntryDto>> GetHistoryAsync(
        string userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var games =
            from game in database.Games.AsNoTracking()
            join player in database.GamePlayers.AsNoTracking() on game.Id equals player.GameId
            where player.UserId == userId && game.Status == GameStatus.Completed && game.CompletedAt != null
            select new { game.Id, CompletedAt = game.CompletedAt!.Value, game.Outcome, player.Role };

        var total = await games.CountAsync(cancellationToken);
        var rows = await games
            .OrderByDescending(row => row.CompletedAt)
            .ThenBy(row => row.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(row => new
            {
                row.Id,
                row.CompletedAt,
                row.Outcome,
                row.Role,
                Points = database.ScoreEntries
                    .Where(entry => entry.GameId == row.Id && entry.UserId == userId)
                    .Sum(entry => (int?)entry.Delta) ?? 0
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(row => new HistoryEntryDto(
            row.Id,
            DateTime.SpecifyKind(row.CompletedAt, DateTimeKind.Utc),
            row.Role.ToString(),
            row.Outcome?.ToString() ?? string.Empty,
            row.Points,
            $"/games/{row.Id}/result")).ToArray();
        return new PagedResult<HistoryEntryDto>(items, page, pageSize, total);
    }

    public async Task<IReadOnlyList<AchievementInfoDto>> GetAchievementCatalogAsync(
        string userId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var latestSettings = await database.SettingsVersions.AsNoTracking()
            .OrderByDescending(version => version.VersionNo)
            .Select(version => (Guid?)version.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (latestSettings is null) return [];

        var definitions = await database.AchievementDefinitions.AsNoTracking()
            .Where(definition => definition.SettingsVersionId == latestSettings)
            .Select(definition => new { definition.Code, definition.Name, definition.CriteriaJson })
            .ToListAsync(cancellationToken);
        var parsed = definitions
            .Select(definition => (definition.Code, definition.Name, Criteria: AchievementCriteriaParser.Parse(definition.CriteriaJson)))
            // Settings saved before a metric was retired may still list it; it can never be earned, so hide it.
            .Where(item => SettingsValidator.Metrics.Contains(item.Criteria.Metric))
            .ToArray();

        // The same measures the awarding uses, so the progress shown matches what will earn it.
        var rows = await achievementData.GetCompletedGameHistoryAsync([userId], cancellationToken);
        return parsed
            .Select(item => new AchievementInfoDto(
                item.Code, item.Name, item.Criteria.Metric, item.Criteria.Minimum,
                AchievementMetrics.Measure(item.Criteria.Metric, rows)))
            .OrderBy(info => Array.IndexOf(SettingsValidator.Metrics, info.Metric))
            .ThenBy(info => info.Minimum)
            .ToArray();
    }

    internal static IQueryable<ScoreEntry> CompletedScores(AppDbContext database) =>
        from entry in database.ScoreEntries.AsNoTracking()
        join game in database.Games.AsNoTracking() on entry.GameId equals game.Id
        where game.Status == GameStatus.Completed
        select entry;
}
