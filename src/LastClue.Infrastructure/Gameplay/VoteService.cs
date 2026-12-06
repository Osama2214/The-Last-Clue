using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Records one immutable detective vote. The guard runs inside the serialized game transaction;
/// the vote is validated against the current round, the accusation budget and the target's active
/// status, and the resolution step runs in the same transaction so a matching pair arrests at once.
/// </summary>
internal sealed class VoteService(
    AppDbContext database,
    GameCommandRunner runner,
    GameActionGuard guard,
    IAccusationResolutionService resolution) : IVoteService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GameCommandResponse> VoteAsync(
        Guid gameId,
        string userId,
        Guid idempotencyKey,
        VoteInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var phase = GameActionRules.ParsePhase(input.Phase);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "vote", gameId, input.ExpectedStateVersion, new
            {
                targetUserId = input.TargetUserId,
                evidenceKeys = input.EvidenceKeys,
                reason = input.Reason,
                round = input.Round,
                phase = input.Phase,
                expectedStateVersion = input.ExpectedStateVersion
            });

        return await runner.ExecuteGameActionAsync(
            request,
            (game, _) => AuthorizeAsync(game, userId),
            (game, now, token) => GuardAsync(game, userId, input, phase, now, token),
            async (game, now, nextVersion, token) =>
            {
                // Accusations belong to the Accusation phase only.
                if (game.Phase != Phase.Accusation)
                    throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
                if (string.IsNullOrWhiteSpace(input.TargetUserId))
                    throw new ValidationException("Select an active suspect.");

                var target = game.Players.SingleOrDefault(player =>
                    string.Equals(player.UserId, input.TargetUserId, StringComparison.Ordinal))
                    ?? throw new ValidationException("Select an active suspect.");
                if (target.Role == GameRole.Detective)
                    throw new ForbiddenException();
                if (!target.IsActive || target.IsArrested || target.DepartedAt is not null)
                    throw new ForbiddenException();

                if (game.AccusationsUsed >= GameRules.MaximumAccusations)
                    throw new ConflictException(DomainErrorCode.Duplicate);
                if (game.Votes.Any(vote => vote.Round == game.Round
                    && string.Equals(vote.DetectiveId, userId, StringComparison.Ordinal)))
                    throw new ConflictException(DomainErrorCode.Duplicate);
                if (game.Arrests.Any(arrest => arrest.Round == game.Round))
                    throw new ConflictException(DomainErrorCode.Duplicate);
                // One trial per round: once the accusation is filed, the table decides.
                if (game.Trials.Any(trial => trial.Round == game.Round))
                    throw new ConflictException(DomainErrorCode.Duplicate);

                var evidence = (input.EvidenceKeys ?? [])
                    .Where(key => !string.IsNullOrWhiteSpace(key))
                    .Select(key => key.Trim())
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (evidence.Length > TrialRules.MaximumEvidence)
                    throw new ValidationException($"Attach at most {TrialRules.MaximumEvidence} clues.");
                if (evidence.Length > 0)
                {
                    // Only clues already out, that a detective can see.
                    var visible = await database.GameClues
                        .Where(clue => clue.GameId == game.Id
                            && clue.ReleasedAt != null
                            && (clue.Audience == ClueAudience.Public || clue.Audience == ClueAudience.Detectives))
                        .Select(clue => clue.ClueKey)
                        .ToListAsync(token);
                    if (evidence.Any(key => !visible.Contains(key)))
                        throw new ValidationException("Attach only clues you have seen.");
                    // A doubted clue cannot back an accusation until a detective examines it.
                    var disputed = InvestigationRules.Disputed(game);
                    if (evidence.Any(disputed.Contains))
                        throw new ValidationException("A disputed clue cannot be evidence. Examine it first.");
                }
                var reason = string.IsNullOrWhiteSpace(input.Reason)
                    ? null
                    : GameActionRules.RequireText(input.Reason, TrialRules.ReasonMaxLength, "Reason");

                var vote = new AccusationVote
                {
                    GameId = game.Id,
                    Round = game.Round,
                    DetectiveId = userId,
                    TargetId = target.UserId,
                    SubmittedAt = now,
                    EvidenceJson = TrialRules.Write(evidence),
                    Reason = reason
                };
                database.AccusationVotes.Add(vote);
                if (!game.Votes.Contains(vote))
                    game.Votes.Add(vote);

                var result = await resolution.ResolveAsync(game, now, nextVersion, token);
                var response = new VoteResponseDto(
                    new VoteDto(vote.Round, vote.DetectiveId, vote.TargetId, vote.SubmittedAt),
                    result.Arrest is null
                        ? null
                        : new VoteArrestDto(
                            result.Arrest.Round,
                            result.Arrest.TargetId,
                            !result.Arrest.IsCriminal,
                            result.Arrest.ArrestedAt),
                    result.Outcome?.ToString(),
                    nextVersion);

                return new GameCommandChange(
                    new GameCommandResponse(
                        StatusCodes.Status200OK,
                        JsonSerializer.SerializeToElement(response, JsonOptions)),
                    result.Events);
            },
            cancellationToken);
    }

    private static Task AuthorizeAsync(Game game, string userId)
    {
        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();
        if (!player.IsActive || player.IsArrested || player.DepartedAt is not null)
            throw new ForbiddenException();

        return Task.CompletedTask;
    }

    private async Task GuardAsync(
        Game game, string userId, VoteInput input, Phase phase, DateTime now, CancellationToken cancellationToken)
    {
        await guard.RequireDetectiveAsync(
            game, userId, input.Round, phase, input.ExpectedStateVersion, now, cancellationToken);
    }
}
