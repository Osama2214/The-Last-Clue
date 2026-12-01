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

/// <summary>Accepts up to two detective questions per round and assigns their slots on the server.</summary>
internal sealed class QuestionService(
    AppDbContext database,
    GameCommandRunner runner,
    GameActionGuard guard) : IQuestionService
{
    private const byte MaximumQuestionsPerRound = 2;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GameCommandResponse> AskAsync(
        Guid gameId,
        string userId,
        Guid idempotencyKey,
        QuestionInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var phase = GameActionRules.ParsePhase(input.Phase);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "question", gameId, input.ExpectedStateVersion, new
            {
                targetUserId = input.TargetUserId,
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
                var limit = Math.Min(settings.TextLimits.Question, InputRules.QuestionMaxLength);
                var text = GameActionRules.RequireText(input.Text, limit, "Question");

                var target = game.Players.SingleOrDefault(player => player.UserId == input.TargetUserId)
                    ?? throw new ValidationException("Select an active suspect.");
                if (target.Role == GameRole.Detective || !target.IsActive || target.IsArrested || target.DepartedAt is not null)
                {
                    throw new ForbiddenException();
                }

                var usedSlots = await database.Questions
                    .Where(question => question.GameId == game.Id
                        && question.Round == game.Round
                        && question.DetectiveId == userId)
                    .Select(question => question.Slot)
                    .ToListAsync(token);

                if (usedSlots.Count >= MaximumQuestionsPerRound)
                {
                    throw new ConflictException(DomainErrorCode.Duplicate);
                }

                byte slot;
                if (usedSlots.Count == 0)
                {
                    slot = 1;
                }
                else if (usedSlots.Count == 1)
                {
                    slot = usedSlots[0] == 1 ? (byte)2 : (byte)1;
                }
                else
                {
                    throw new ConflictException(DomainErrorCode.Duplicate);
                }

                var question = new Question
                {
                    Id = Guid.NewGuid(),
                    GameId = game.Id,
                    Round = game.Round,
                    DetectiveId = userId,
                    Slot = slot,
                    TargetId = input.TargetUserId,
                    Text = text,
                    AskedAt = now
                };
                database.Questions.Add(question);

                var payload = JsonSerializer.Serialize(new
                {
                    action = "question",
                    questionId = question.Id,
                    round = question.Round,
                    detectiveUserId = userId,
                    targetUserId = question.TargetId,
                    text = question.Text,
                    slot = question.Slot,
                    askedAt = question.AskedAt,
                    stateVersion = nextVersion
                }, JsonOptions);

                return new GameCommandChange(
                    new GameCommandResponse(StatusCodes.Status201Created, JsonSerializer.SerializeToElement(new
                    {
                        id = question.Id,
                        round = question.Round,
                        detectiveUserId = userId,
                        targetUserId = question.TargetId,
                        slot = question.Slot,
                        text = question.Text,
                        askedAt = question.AskedAt,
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
        Game game, string userId, QuestionInput input, Phase phase, DateTime now, CancellationToken cancellationToken)
    {
        await guard.RequireDetectiveAsync(
            game, userId, input.Round, phase, input.ExpectedStateVersion, now, cancellationToken);
    }
}
