using LastClue.Application.Admin;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Progress;
using LastClue.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>Admin-only screens. Changes go through the audited admin API from admin.js.</summary>
[Authorize(Policy = "AdminOnly")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin")]
public sealed class AdminPagesController(
    IAdminUserService users,
    IAdminGameMonitor games,
    ICaseLibraryService cases,
    IAdminSettingsService settings,
    IAuditService audit) : Controller
{
    [HttpGet("")]
    public IActionResult Index() => Redirect("/admin/users");

    [HttpGet("users")]
    public async Task<IActionResult> Users(int? page, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, Paging.MaxPageSize);
        return View("~/Views/AdminPages/Users.cshtml", await users.ListAsync(p, size, cancellationToken));
    }

    [HttpGet("games")]
    public async Task<IActionResult> Games(string? status, int? page, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, Paging.MaxPageSize);
        PagedResult<AdminGameStatusDto> list;
        try
        {
            list = await games.ListAsync(status, p, size, cancellationToken);
        }
        catch (ValidationException)
        {
            return Redirect("/admin/games");
        }

        return View("~/Views/AdminPages/Games.cshtml", new AdminGamesViewModel(list, status));
    }

    [HttpGet("cases")]
    public async Task<IActionResult> Cases(CancellationToken cancellationToken) =>
        View("~/Views/AdminPages/Cases.cshtml", await cases.GetLibraryAsync(cancellationToken));

    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken cancellationToken)
    {
        AdminSettingsDto? current = null;
        try
        {
            current = await settings.GetCurrentAsync(cancellationToken);
        }
        catch (NotFoundException)
        {
        }

        return View("~/Views/AdminPages/Settings.cshtml", current);
    }

    [HttpGet("audit")]
    public async Task<IActionResult> Audit(int? page, CancellationToken cancellationToken)
    {
        var (p, size) = Paging.Normalize(page, Paging.MaxPageSize);
        return View("~/Views/AdminPages/Audit.cshtml", await audit.GetAsync(p, size, cancellationToken));
    }
}
