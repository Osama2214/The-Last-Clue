using System.Diagnostics;
using System.Security.Claims;
using LastClue.Application.Interfaces;
using LastClue.Application.Rooms;
using Microsoft.AspNetCore.Mvc;
using LastClue.Web.Models;

namespace LastClue.Web.Controllers;

public sealed class HomeController(IRoomService rooms, IUserRepository users) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var membership = id is null ? null : await rooms.GetActiveMembershipAsync(id, cancellationToken);
        var user = id is null ? null : await users.GetUserAsync(id, cancellationToken);
        var profile = user is null ? null : new AvatarViewModel(user.DisplayName, user.AvatarSeed);
        return View(new HomeIndexViewModel(membership, profile));
    }

    public IActionResult Privacy() => View();

    public IActionResult Terms() => View();

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
