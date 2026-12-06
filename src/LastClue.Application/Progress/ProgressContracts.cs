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

/// <summary>One achievement the current settings offer, what earns it, and how far the player is.</summary>
public sealed record AchievementInfoDto(string Code, string Name, string Metric, int Minimum, long Progress)
{
    /// <summary>A secret achievement keeps its name and goal hidden until it is earned.</summary>
    public bool Secret => Gameplay.AchievementMetrics.IsSecret(Metric);
}

public sealed record ProfileDto(
    string UserId,
    string DisplayName,
    string Initials,
    string AvatarSeed,
    long TotalPoints,
    string? RankCode,
    string? RankName,
    IReadOnlyList<AchievementDto> Achievements,
    ProgressionDto? Progression = null);

/// <summary>A title the player can pick, and what unlocks it.</summary>
public sealed record TitleDto(string Code, string Name, bool Unlocked, int? Level, string? AchievementCode);

/// <summary>The player's XP, level, chosen title, and what the levels unlock.</summary>
public sealed record ProgressionDto(
    long Xp,
    int Level,
    long LevelStartXp,
    long NextLevelXp,
    string? TitleCode,
    string? TitleName,
    IReadOnlyList<TitleDto> Titles,
    IReadOnlyDictionary<string, int> AvatarLevels)
{
    public bool IsMaxLevel => Level >= LevelCurve.MaxLevel;
    public int Percent => IsMaxLevel || NextLevelXp <= LevelStartXp ? 100
        : (int)Math.Clamp((Xp - LevelStartXp) * 100 / (NextLevelXp - LevelStartXp), 0, 100);
}

/// <summary>An achievement earned in one game.</summary>
public sealed record EarnedAchievementDto(string Code, string Name, bool Secret);

/// <summary>What one finished game did for the player: the XP, the level change and what it unlocked.</summary>
public sealed record GameProgressDto(
    int Gained,
    IReadOnlyList<XpLine> Breakdown,
    long XpBefore,
    long XpAfter,
    int LevelBefore,
    int LevelAfter,
    long LevelStartXp,
    long NextLevelXp,
    IReadOnlyList<EarnedAchievementDto> Achievements,
    IReadOnlyList<TitleDto> NewTitles,
    IReadOnlyList<string> NewAvatars)
{
    public bool LevelledUp => LevelAfter > LevelBefore;
    public int Percent => LevelAfter >= LevelCurve.MaxLevel || NextLevelXp <= LevelStartXp ? 100
        : (int)Math.Clamp((XpAfter - LevelStartXp) * 100 / (NextLevelXp - LevelStartXp), 0, 100);
    /// <summary>Where the bar starts: the old XP inside the new level, or empty after a level-up.</summary>
    public int StartPercent => LevelledUp || NextLevelXp <= LevelStartXp ? 0
        : (int)Math.Clamp((XpBefore - LevelStartXp) * 100 / (NextLevelXp - LevelStartXp), 0, 100);
}

public sealed record HistoryEntryDto(
    Guid GameId,
    DateTime CompletedAt,
    string Role,
    string Outcome,
    int Points,
    string ResultUrl);

/// <summary>A player's own profile and completed-game history.</summary>
public interface IProfileService
{
    /// <summary>The caller's own progress: points from completed games, rank and achievements.</summary>
    Task<ProfileDto> GetMeAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>The caller's completed games, newest first. Never another user's rows.</summary>
    Task<PagedResult<HistoryEntryDto>> GetHistoryAsync(
        string userId, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>Every achievement in the latest settings, earned or not, with the player's progress.</summary>
    Task<IReadOnlyList<AchievementInfoDto>> GetAchievementCatalogAsync(
        string userId, DateTime utcNow, CancellationToken cancellationToken = default);

    /// <summary>The XP and unlocks one completed game gave the player, or null when it gave none.</summary>
    Task<GameProgressDto?> GetGameProgressAsync(Guid gameId, string userId, CancellationToken cancellationToken = default);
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
