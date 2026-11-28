using System.Security.Claims;
using LastClue.Application.GameState;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>Administrative case-library operations. All actions are admin-only.</summary>
[Authorize(Policy = "AdminOnly")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminController(ICaseLibraryService cases) : ApiControllerBase
{
    /// <summary>Creates the first five reviewed fallback families in one transaction.</summary>
    [HttpPost("cases/bootstrap")]
    public async Task<IActionResult> Bootstrap([FromBody] BootstrapRequest request, CancellationToken cancellationToken)
    {
        var result = await cases.BootstrapAsync(
            request,
            User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}
