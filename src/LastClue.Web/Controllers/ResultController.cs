using System.Security.Claims;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>
/// Serves the terminal result screen at <c>/games/{gameId}/result</c>. The page carries only the
/// authorized result: a completed game shows the solution and every player's breakdown, while a
/// cancelled game shows the safe reason and a zero score effect. An active game redirects back to
/// the game screen.
/// </summary>
[Authorize(Policy = "PlayerOnly")]
[Route("games/{gameId:guid}/result")]
public sealed class ResultController(IResultService results) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Guid gameId, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return Challenge();

        object result;
        try
        {
            result = await results.GetAsync(gameId, userId, cancellationToken);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (ConflictException)
        {
            // The game is still active or starting: the game screen owns the live state.
            return RedirectToAction("Index", "Game", new { gameId });
        }

        return View("~/Views/Game/Result.cshtml", Build(result));
    }

    private static ResultPageViewModel Build(object result) => result switch
    {
        CompletedResultDto completed => new ResultPageViewModel(
            completed.GameId,
            completed.RoomId,
            completed.Status,
            completed.Outcome,
            ResultPageViewModel.DescribeOutcome(completed.Outcome),
            completed.Solution,
            null,
            completed.CompletedAt,
            completed.MyUserId,
            completed.MyTotal,
            completed.Players.Select(player => new ResultPlayerViewModel(
                player.UserId,
                player.Name ?? player.UserId,
                player.Role,
                player.CharacterKey,
                player.Total,
                player.Entries
                    .Select(entry => new ResultScoreEntryViewModel(
                        entry.EventKey,
                        ResultPageViewModel.DescribeEvent(entry.EventKey),
                        entry.Delta))
                    .ToArray(),
                string.Equals(player.UserId, completed.MyUserId, StringComparison.Ordinal))).ToArray()),

        CancelledResultDto cancelled => new ResultPageViewModel(
            cancelled.GameId,
            cancelled.RoomId,
            cancelled.Status,
            null,
            ResultPageViewModel.DescribeOutcome(null),
            null,
            cancelled.CancellationReason,
            cancelled.CompletedAt,
            null,
            0,
            cancelled.Players.Select(player => new ResultPlayerViewModel(
                player.UserId,
                player.Name ?? player.UserId,
                player.Role,
                player.CharacterKey,
                player.Total,
                player.Entries
                    .Select(entry => new ResultScoreEntryViewModel(
                        entry.EventKey,
                        ResultPageViewModel.DescribeEvent(entry.EventKey),
                        entry.Delta))
                    .ToArray(),
                false)).ToArray()),

        _ => throw new InvalidOperationException("The result service returned an unsupported result.")
    };
}
