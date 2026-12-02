using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Progress;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Progress;

/// <summary>
/// Reads a player's own progress. Points only come from score entries of completed games, so a
/// cancelled game never changes a profile, a history row or a leaderboard.
/// </summary>
internal sealed class ProfileService(AppDbContext database) : IProfileService
{
    public async Task<ProfileDto> GetMeAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var user = await database.Users.AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new { candidate.Id, candidate.DisplayName, candidate.AvatarSeed })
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
            achievements);
    }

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

    internal static IQueryable<ScoreEntry> CompletedScores(AppDbContext database) =>
        from entry in database.ScoreEntries.AsNoTracking()
        join game in database.Games.AsNoTracking() on entry.GameId equals game.Id
        where game.Status == GameStatus.Completed
        select entry;
}

/// <summary>
/// Weekly and overall leaderboards. The week runs from Monday 00:00 UTC up to, but excluding,
/// the next Monday, by game completion time. Ties are broken by the stable user id.
/// </summary>
internal sealed class LeaderboardService(AppDbContext database, IClock clock) : ILeaderboardService
{
    public async Task<LeaderboardDto> GetAsync(string period, CancellationToken cancellationToken = default)
    {
        var normalized = period?.Trim().ToLowerInvariant();
        var scores = ProfileService.CompletedScores(database);
        DateTime? weekStart = null, weekEnd = null;

        switch (normalized)
        {
            case LeaderboardPeriods.Weekly:
                var (start, end) = LeaderboardWeek.For(clock.UtcNow);
                weekStart = start;
                weekEnd = end;
                scores = scores.Where(entry => entry.CompletedAt >= start && entry.CompletedAt < end);
                break;
            case LeaderboardPeriods.Overall:
                break;
            default:
                throw new ValidationException("The period must be weekly or overall.");
        }

        var totals = await scores
            .GroupBy(entry => entry.UserId)
            .Select(group => new { UserId = group.Key, Points = group.Sum(entry => (long)entry.Delta) })
            .ToListAsync(cancellationToken);

        // Order in memory so the tie-break is the exact ordinal user id, whatever the collation.
        var top = totals
            .OrderByDescending(row => row.Points)
            .ThenBy(row => row.UserId, StringComparer.Ordinal)
            .Take(LeaderboardPeriods.MaxRows)
            .ToArray();

        var ids = top.Select(row => row.UserId).ToArray();
        var users = await database.Users.AsNoTracking()
            .Where(user => ids.Contains(user.Id))
            .Select(user => new { user.Id, user.DisplayName, user.AvatarSeed })
            .ToDictionaryAsync(user => user.Id, cancellationToken);

        var rows = top.Select((row, index) => new LeaderboardRowDto(
            index + 1,
            row.UserId,
            users.TryGetValue(row.UserId, out var user) ? user.DisplayName : string.Empty,
            users.TryGetValue(row.UserId, out var seed) ? seed.AvatarSeed : string.Empty,
            row.Points)).ToArray();

        return new LeaderboardDto(normalized!, weekStart, weekEnd, rows);
    }
}
