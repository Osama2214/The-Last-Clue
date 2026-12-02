using LastClue.Application.Progress;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>
/// Weekly (Monday 00:00 UTC up to the next Monday, by game completion time) and overall
/// leaderboards over completed games only. Ties are ordered by user id.
/// </summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LeaderboardsController(ILeaderboardService leaderboards) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(string? period, CancellationToken cancellationToken) =>
        Ok(await leaderboards.GetAsync(period ?? LeaderboardPeriods.Weekly, cancellationToken));
}
