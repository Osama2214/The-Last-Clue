namespace LastClue.Application.Progress;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public static class Paging
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Clamps a requested page to sane bounds: pages start at 1, sizes 1-50.</summary>
    public static (int Page, int PageSize) Normalize(int? page, int? pageSize) =>
        (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize));
}

public sealed record AchievementDto(string Code, string Name, Guid GameId, DateTime AwardedAt);

public sealed record ProfileDto(
    string UserId,
    string DisplayName,
    string Initials,
    string AvatarSeed,
    long TotalPoints,
    string? RankCode,
    string? RankName,
    IReadOnlyList<AchievementDto> Achievements);

public sealed record HistoryEntryDto(
    Guid GameId,
    DateTime CompletedAt,
    string Role,
    string Outcome,
    int Points,
    string ResultUrl);

public sealed record LeaderboardRowDto(int Rank, string UserId, string DisplayName, string AvatarSeed, long Points);

public sealed record LeaderboardDto(
    string Period,
    DateTime? WeekStart,
    DateTime? WeekEnd,
    IReadOnlyList<LeaderboardRowDto> Rows);

/// <summary>A player's own profile and completed-game history.</summary>
public interface IProfileService
{
    /// <summary>The caller's own progress: points from completed games, rank and achievements.</summary>
    Task<ProfileDto> GetMeAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>The caller's completed games, newest first. Never another user's rows.</summary>
    Task<PagedResult<HistoryEntryDto>> GetHistoryAsync(
        string userId, int page, int pageSize, CancellationToken cancellationToken = default);
}

/// <summary>The weekly and overall leaderboards built from completed games.</summary>
public interface ILeaderboardService
{
    Task<LeaderboardDto> GetAsync(string period, CancellationToken cancellationToken = default);
}

public static class LeaderboardPeriods
{
    public const string Weekly = "weekly";
    public const string Overall = "overall";
    public const int MaxRows = 100;
}

/// <summary>
/// The leaderboard week: Monday 00:00 UTC up to, but excluding, the next Monday 00:00 UTC.
/// </summary>
public static class LeaderboardWeek
{
    public static (DateTime Start, DateTime End) For(DateTime utcNow)
    {
        var day = DateTime.SpecifyKind(utcNow.Date, DateTimeKind.Utc);
        var sinceMonday = ((int)day.DayOfWeek + 6) % 7;
        var start = day.AddDays(-sinceMonday);
        return (start, start.AddDays(7));
    }
}

public static class Initials
{
    /// <summary>Up to two initials, the same way the avatar partial builds them.</summary>
    public static string From(string? displayName) =>
        string.Concat((displayName ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Take(2)
            .Select(part => System.Globalization.StringInfo.GetNextTextElement(part))).ToUpperInvariant();
}
