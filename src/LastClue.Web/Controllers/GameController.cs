using System.Security.Claims;
using LastClue.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>Serves the game screen shell. All game data is fetched through the authorized state API.</summary>
[Authorize(Policy = "PlayerOnly")]
[Route("games/{gameId:guid}")]
public sealed class GameController : Controller
{
    [HttpGet]
    public IActionResult Index(Guid gameId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return Challenge();

        return View(new GamePageViewModel(gameId, userId));
    }
}
