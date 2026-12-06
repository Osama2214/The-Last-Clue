using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Security;
using Microsoft.AspNetCore.Http;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// The trial's two player actions, each under the game lock: one line in the discussion (the
/// accused's defense, or one note from anyone else in play) and one ballot in the vote. The last
/// ballot closes the vote at once instead of waiting for the clock.
/// </summary>
internal sealed class TrialService(
    GameCommandRunner runner,
    IGameAuthorization authorization,
    AccusationResolutionService resolution) : ITrialService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GameCommandResponse> AddNoteAsync(
        Guid gameId, string userId, Guid idempotencyKey, TrialNoteInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "trial-note", gameId, input.ExpectedStateVersion, new
            {
                text = input.Text,
                round = input.Round,
                expectedStateVersion = input.ExpectedStateVersion
            });

        return await runner.ExecuteGameActionAsync(
            request,
            (game, _) => RequireInPlay(game, userId),
            (game, now, token) => GuardAsync(game, userId, input.Round, input.ExpectedStateVersion, TrialStage.Discussion, now, token),
            (game, now, nextVersion, _) =>
            {
                var trial = OpenTrial(game);
                var text = GameActionRules.RequireText(input.Text, TrialRules.NoteMaxLength, "Note");
                var notes = TrialRules.Notes(trial).ToList();
                if (notes.Any(note => string.Equals(note.AuthorId, userId, StringComparison.Ordinal)))
                    throw new ConflictException(DomainErrorCode.Duplicate);

                var isDefense = string.Equals(trial.TargetId, userId, StringComparison.Ordinal);
                notes.Add(new TrialNote(userId, text, isDefense, now));
                trial.NotesJson = TrialRules.Write(notes);

                return Task.FromResult(new GameCommandChange(
                    new GameCommandResponse(StatusCodes.Status201Created, JsonSerializer.SerializeToElement(new
                    {
                        round = trial.Round,
                        isDefense,
                        stateVersion = nextVersion
                    }, JsonOptions)),
                    [Event(game, trial, isDefense ? "trial-defense" : "trial-note", nextVersion)]));
            },
            cancellationToken);
    }

    public async Task<GameCommandResponse> CastBallotAsync(
        Guid gameId, string userId, Guid idempotencyKey, TrialBallotInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "trial-ballot", gameId, input.ExpectedStateVersion, new
            {
                guilty = input.Guilty,
                round = input.Round,
                expectedStateVersion = input.ExpectedStateVersion
            });

        return await runner.ExecuteGameActionAsync(
            request,
            (game, _) => RequireInPlay(game, userId),
            (game, now, token) => GuardAsync(game, userId, input.Round, input.ExpectedStateVersion, TrialStage.Voting, now, token),
            async (game, now, nextVersion, token) =>
            {
                var trial = OpenTrial(game);
                if (!TrialRules.Voters(game, trial).Any(player => string.Equals(player.UserId, userId, StringComparison.Ordinal)))
                    throw new ForbiddenException();

                var ballots = TrialRules.Ballots(trial).ToList();
                if (ballots.Any(ballot => string.Equals(ballot.VoterId, userId, StringComparison.Ordinal)))
                    throw new ConflictException(DomainErrorCode.Duplicate);
                ballots.Add(new TrialBallot(userId, input.Guilty, now));
                trial.BallotsJson = TrialRules.Write(ballots);

                var events = new List<OutboxMessage> { Event(game, trial, "trial-ballot", nextVersion) };
                GameCommandResponse? response = null;
                var voters = TrialRules.Voters(game, trial).Select(player => player.UserId).ToHashSet(StringComparer.Ordinal);
                if (voters.All(voter => ballots.Any(ballot => ballot.VoterId == voter)))
                {
                    var verdict = await resolution.CloseAsync(game, trial, now, nextVersion, token);
                    events.AddRange(verdict.Events);
                    response = verdict.Response;
                }

                return new GameCommandChange(
                    response ?? new GameCommandResponse(StatusCodes.Status201Created, JsonSerializer.SerializeToElement(new
                    {
                        round = trial.Round,
                        stateVersion = nextVersion
                    }, JsonOptions)),
                    events);
            },
            cancellationToken);
    }

    private static Task RequireInPlay(Game game, string userId)
    {
        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();
        if (!player.IsActive || player.IsArrested || player.DepartedAt is not null)
            throw new ForbiddenException();
        return Task.CompletedTask;
    }

    private async Task GuardAsync(
        Game game, string userId, byte round, long expectedStateVersion, TrialStage stage, DateTime now, CancellationToken cancellationToken)
    {
        await authorization.RequirePlayerAccountAsync(userId, cancellationToken);
        var player = authorization.RequireMember(game, userId);
        authorization.RequireActive(game, player);
        authorization.RequireNotPaused(game);

        if (game.Round != round || game.Phase != Phase.Accusation)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        if (game.PhaseEndsAt is not { } deadline || now >= deadline)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        if (expectedStateVersion > game.StateVersion)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

        var trial = game.Trials.FirstOrDefault(candidate => candidate.Round == game.Round);
        if (trial is null || trial.Stage != stage)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
    }

    private static AccusationTrial OpenTrial(Game game) =>
        game.Trials.FirstOrDefault(candidate => candidate.Round == game.Round && candidate.Stage != TrialStage.Closed)
        ?? throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);

    private static OutboxMessage Event(Game game, AccusationTrial trial, string action, long stateVersion) => new()
    {
        Audience = OutboxAudience.Public,
        EventType = GameEvents.PublicActionAdded,
        PayloadJson = JsonSerializer.Serialize(new
        {
            action,
            gameId = game.Id,
            round = trial.Round,
            stage = trial.Stage.ToString(),
            stateVersion
        }, JsonOptions)
    };
}
