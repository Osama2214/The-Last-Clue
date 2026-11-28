using System.Diagnostics;
using System.Security.Claims;
using LastClue.Application.Rooms;
using Microsoft.AspNetCore.Mvc;
using LastClue.Web.Models;

namespace LastClue.Web.Controllers;

public sealed class HomeController(IRoomService rooms) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var membership = id is null ? null : await rooms.GetActiveMembershipAsync(id, cancellationToken);
        return View(new HomeIndexViewModel(membership));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
