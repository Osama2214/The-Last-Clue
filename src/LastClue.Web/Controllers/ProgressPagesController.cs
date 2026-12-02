using System.Security.Claims;
using LastClue.Application.Exceptions;
using LastClue.Application.Progress;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>The profile and leaderboard screens. Both render the caller's own data only.</summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProgressPagesController(IProfileService profiles, ILeaderboardService leaderboards) : Controller
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("/profile")]
    public async Task<IActionResult> Profile(int? page, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, Paging.DefaultPageSize);
        var profile = await profiles.GetMeAsync(UserId, cancellationToken);
        var history = await profiles.GetHistoryAsync(UserId, p, size, cancellationToken);
        return View("~/Views/Progress/Profile.cshtml", new Models.ProfilePageViewModel(profile, history));
    }

    [HttpGet("/leaderboard")]
    public async Task<IActionResult> Leaderboard(string? period, CancellationToken cancellationToken)
    {
        LeaderboardDto board;
        try
        {
            board = await leaderboards.GetAsync(period ?? LeaderboardPeriods.Weekly, cancellationToken);
        }
        catch (ValidationException)
        {
            return RedirectToAction(nameof(Leaderboard), new { period = LeaderboardPeriods.Weekly });
        }

        return View("~/Views/Progress/Leaderboard.cshtml", new Models.LeaderboardPageViewModel(board, UserId));
    }
}
