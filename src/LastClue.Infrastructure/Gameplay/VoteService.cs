using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;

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

                var vote = new AccusationVote
                {
                    GameId = game.Id,
                    Round = game.Round,
                    DetectiveId = userId,
                    TargetId = target.UserId,
                    SubmittedAt = now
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
