using LastClue.Application.Progress;

namespace LastClue.Web.Models;

public sealed record ProfilePageViewModel(
    ProfileDto Profile,
    PagedResult<HistoryEntryDto> History,
    IReadOnlyList<AchievementInfoDto>? Catalog = null)
{
    public int PageCount => Math.Max(1, (History.TotalCount + History.PageSize - 1) / History.PageSize);
}

public sealed record AdminGamesViewModel(
    PagedResult<LastClue.Application.GameState.AdminGameStatusDto> Games, string? Status);
