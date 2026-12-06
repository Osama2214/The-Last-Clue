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
public sealed class ResultController(IResultService results, LastClue.Application.Progress.IProfileService profiles) : Controller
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

        var model = Build(result);
        // The XP and unlocks this game gave the reader (none for a cancelled game).
        if (model.IsCompleted)
            model = model with { Progress = await profiles.GetGameProgressAsync(gameId, userId, cancellationToken) };
        return View("~/Views/Game/Result.cshtml", model);
    }

    private static ResultPageViewModel Build(object result) => result switch
    {
        CompletedResultDto completed => WithReveal(new ResultPageViewModel(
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
                string.Equals(player.UserId, completed.MyUserId, StringComparison.Ordinal),
                player.AvatarSeed,
                player.CharacterName,
                player.CharacterRole)).ToArray()), completed),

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
                false,
                player.AvatarSeed)).ToArray()),

        _ => throw new InvalidOperationException("The result service returned an unsupported result.")
    };

    /// <summary>Adds what the closing reveal shows: the timeline, the trail of clues and the awards.</summary>
    private static ResultPageViewModel WithReveal(ResultPageViewModel model, CompletedResultDto completed) => model with
    {
        Timeline = completed.Timeline ?? [],
        Clues = completed.Clues ?? [],
        Awards = ResultPageViewModel.BuildAwards(model.Players, completed.Stats, completed.Outcome)
    };
}
