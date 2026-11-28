using System.Security.Claims;
using LastClue.Application.GameState;
using LastClue.Infrastructure.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>
/// Serves the role-scoped game state. The audience is resolved on the server from the
/// caller's membership, role and status; the client never selects a view.
/// </summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GamesController(IGameStateService states) : ApiControllerBase
{
    [HttpGet("{gameId:guid}/state")]
    public async Task<IActionResult> GetState(Guid gameId, CancellationToken cancellationToken) =>
        Ok(await states.GetAsync(
            gameId,
            User.FindFirstValue(ClaimTypes.NameIdentifier)!,
            User.IsInRole(AccountIdentity.Admin),
            cancellationToken));
}
