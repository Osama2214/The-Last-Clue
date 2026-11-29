using System.Text.Json;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Security;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>Accepts one answer from the active suspect named by a question.</summary>
internal sealed class AnswerService(
    AppDbContext database,
    GameCommandRunner runner,
    GameActionGuard guard) : IAnswerService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GameCommandResponse> AnswerAsync(
        Guid gameId,
        string userId,
        Guid questionId,
        Guid idempotencyKey,
        AnswerInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var phase = GameActionRules.ParsePhase(input.Phase);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "answer", gameId, input.ExpectedStateVersion, new
            {
                questionId,
                text = input.Text,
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
                var settings = SettingsValidator.Parse(game.SettingsJson);
                var limit = Math.Min(settings.TextLimits.Answer, InputRules.AnswerMaxLength);
                var text = GameActionRules.RequireText(input.Text, limit, "Answer");

                var question = await database.Questions
                    .SingleOrDefaultAsync(candidate => candidate.Id == questionId && candidate.GameId == game.Id, token)
                    ?? throw new NotFoundException();

                if (question.Round != game.Round)
                {
                    throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
                }

                if (!string.Equals(question.TargetId, userId, StringComparison.Ordinal))
                {
                    throw new ForbiddenException();
                }

                if (question.AnswerText is not null)
                {
                    throw new ConflictException(DomainErrorCode.Duplicate);
                }

                question.AnswerText = text;
                question.AnsweredAt = now;

                var payload = JsonSerializer.Serialize(new
                {
                    action = "answer",
                    questionId = question.Id,
                    round = question.Round,
                    targetUserId = userId,
                    answerText = question.AnswerText,
                    answeredAt = question.AnsweredAt,
                    stateVersion = nextVersion
                }, JsonOptions);

                return new GameCommandChange(
                    new GameCommandResponse(StatusCodes.Status200OK, JsonSerializer.SerializeToElement(new
                    {
                        questionId = question.Id,
                        round = question.Round,
                        targetUserId = userId,
                        answerText = question.AnswerText,
                        answeredAt = question.AnsweredAt,
                        stateVersion = nextVersion
                    }, JsonOptions)),
                    [
                        new OutboxMessage
                        {
                            Audience = OutboxAudience.Public,
                            EventType = GameEvents.PublicActionAdded,
                            PayloadJson = payload
                        }
                    ]);
            },
            cancellationToken);
    }

    private static Task AuthorizeAsync(Game game, string userId)
    {
        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();
        if (!player.IsActive || player.IsArrested || player.DepartedAt is not null)
        {
            throw new ForbiddenException();
        }

        return Task.CompletedTask;
    }

    private async Task GuardAsync(
        Game game, string userId, AnswerInput input, Phase phase, DateTime now, CancellationToken cancellationToken)
    {
        await guard.RequireSuspectAsync(
            game, userId, input.Round, phase, input.ExpectedStateVersion, now, cancellationToken);
    }
}
