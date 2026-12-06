using System.Security.Claims;
using LastClue.Application.Commands;
using LastClue.Application.GameState;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Accounts;
using LastClue.Web.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>
/// Serves the role-scoped game state and the round actions. Every write goes through the
/// idempotency filter and the game command runner, which serializes the game transaction.
/// </summary>
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GamesController(
    IGameStateService states,
    IStatementService statements,
    IQuestionService questions,
    IAnswerService answers,
    IVoteService votes,
    IResultService results,
    IDepartureService departures,
    ITrialService trials,
    IInvestigationService investigations) : ApiControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("{gameId:guid}/state")]
    public async Task<IActionResult> GetState(Guid gameId, CancellationToken cancellationToken) =>
        Ok(await states.GetAsync(
            gameId,
            UserId,
            User.IsInRole(AccountIdentity.Admin),
            cancellationToken));

    /// <summary>
    /// Deliberate leave. Allowed in any non-terminal phase, including a shared pause. The
    /// server applies the caller's game role; a host has no separate rule.
    /// </summary>
    [HttpPost("{gameId:guid}/leave")]
    public async Task<IActionResult> Leave(Guid gameId, CancellationToken cancellationToken)
    {
        await departures.DepartAsync(gameId, UserId, DepartureReason.Deliberate, cancellationToken);
        return NoContent();
    }

    [HttpPost("{gameId:guid}/statements")]
    [IdempotencyFilter]
    public async Task<IActionResult> SubmitStatement(
        Guid gameId, [FromBody] StatementInput input, CancellationToken cancellationToken) =>
        CommandResult(await statements.SubmitAsync(
            gameId, UserId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpPost("{gameId:guid}/questions")]
    [IdempotencyFilter]
    public async Task<IActionResult> AskQuestion(
        Guid gameId, [FromBody] QuestionInput input, CancellationToken cancellationToken) =>
        CommandResult(await questions.AskAsync(
            gameId, UserId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpPost("{gameId:guid}/questions/{questionId:guid}/answer")]
    [IdempotencyFilter]
    public async Task<IActionResult> AnswerQuestion(
        Guid gameId, Guid questionId, [FromBody] AnswerInput input, CancellationToken cancellationToken) =>
        CommandResult(await answers.AnswerAsync(
            gameId, UserId, questionId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpPost("{gameId:guid}/votes")]
    [IdempotencyFilter]
    public async Task<IActionResult> Vote(
        Guid gameId, [FromBody] VoteInput input, CancellationToken cancellationToken) =>
        CommandResult(await votes.VoteAsync(
            gameId, UserId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpPost("{gameId:guid}/trial/notes")]
    [IdempotencyFilter]
    public async Task<IActionResult> AddTrialNote(
        Guid gameId, [FromBody] TrialNoteInput input, CancellationToken cancellationToken) =>
        CommandResult(await trials.AddNoteAsync(
            gameId, UserId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpPost("{gameId:guid}/trial/ballots")]
    [IdempotencyFilter]
    public async Task<IActionResult> CastTrialBallot(
        Guid gameId, [FromBody] TrialBallotInput input, CancellationToken cancellationToken) =>
        CommandResult(await trials.CastBallotAsync(
            gameId, UserId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpPost("{gameId:guid}/investigations")]
    [IdempotencyFilter]
    public async Task<IActionResult> Investigate(
        Guid gameId, [FromBody] InvestigationInput input, CancellationToken cancellationToken) =>
        CommandResult(await investigations.ActAsync(
            gameId, UserId, IdempotencyFilterAttribute.GetRequestId(HttpContext), input, cancellationToken));

    [HttpGet("{gameId:guid}/result")]
    public async Task<IActionResult> GetResult(Guid gameId, CancellationToken cancellationToken) =>
        Ok(await results.GetAsync(gameId, UserId, cancellationToken));

    private IActionResult CommandResult(GameCommandResponse response) =>
        new JsonResult(response.Body) { StatusCode = response.StatusCode };
}
