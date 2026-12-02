using System.Security.Claims;
using LastClue.Application.Progress;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>The caller's own progress. There is no route that reads another user's profile.</summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfilesController(IProfileService profiles) : ApiControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken cancellationToken) =>
        Ok(await profiles.GetMeAsync(UserId, cancellationToken));

    [HttpGet("me/history")]
    public async Task<IActionResult> History(int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        return Ok(await profiles.GetHistoryAsync(UserId, p, size, cancellationToken));
    }
}
