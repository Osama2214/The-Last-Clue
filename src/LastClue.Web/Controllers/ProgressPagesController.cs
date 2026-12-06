using System.Security.Claims;
using LastClue.Application.Progress;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>The profile screen. It renders the caller's own data only.</summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProgressPagesController(IProfileService profiles) : Controller
{
    /// <summary>Games per page of the profile's history.</summary>
    private const int HistoryPageSize = 10;

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("/profile")]
    public async Task<IActionResult> Profile(int? page, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, HistoryPageSize);
        var profile = await profiles.GetMeAsync(UserId, cancellationToken);
        var history = await profiles.GetHistoryAsync(UserId, p, size, cancellationToken);
        var catalog = await profiles.GetAchievementCatalogAsync(UserId, DateTime.UtcNow, cancellationToken);
        return View("~/Views/Progress/Profile.cshtml", new Models.ProfilePageViewModel(profile, history, catalog));
    }

}
