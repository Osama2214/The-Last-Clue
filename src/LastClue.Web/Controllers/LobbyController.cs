using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using LastClue.Web.Models;

namespace LastClue.Web.Controllers;

/// <summary>
/// P1-T4-08 — serves the lobby page shell at <c>/rooms/{roomId}/lobby</c>.
///
/// The shell intentionally carries no room data: the room state is fetched by
/// lobby.js through <c>GET /api/v1/rooms/{roomId}</c>, which is where member
/// authorization is actually enforced (outsiders get 404 there). Keeping the page
/// shell empty also means no room data can leak into page source for non-members.
/// </summary>
[Authorize(Policy = "PlayerOnly")]
[Route("rooms/{roomId:guid}/lobby")]
public sealed class LobbyController : Controller
{
    [HttpGet]
    public IActionResult Index(Guid roomId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return Challenge();
        }

        // Explicit path: the view lives with the other room views, while this
        // controller keeps its own name (the API RoomsController already exists).
        return View("~/Views/Rooms/Lobby.cshtml", new LobbyPageViewModel(roomId, userId));
    }
}
