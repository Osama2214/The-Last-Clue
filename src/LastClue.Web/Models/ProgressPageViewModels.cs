using LastClue.Application.Progress;

namespace LastClue.Web.Models;

public sealed record ProfilePageViewModel(ProfileDto Profile, PagedResult<HistoryEntryDto> History)
{
    public int PageCount => Math.Max(1, (History.TotalCount + History.PageSize - 1) / History.PageSize);
}

public sealed record LeaderboardPageViewModel(LeaderboardDto Board, string CurrentUserId)
{
    public bool IsWeekly => Board.Period == LeaderboardPeriods.Weekly;

    /// <summary>"2026-11-30 – 2026-12-06 (UTC)": the last day shown is the Sunday before the end.</summary>
    public string? WeekLabel => Board.WeekStart is { } start && Board.WeekEnd is { } end
        ? $"{start:yyyy-MM-dd} – {end.AddDays(-1):yyyy-MM-dd} (UTC)"
        : null;
}

public sealed record AdminGamesViewModel(
    PagedResult<LastClue.Application.GameState.AdminGameStatusDto> Games, string? Status);
