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

/// <summary>Accepts one immutable statement per suspect, game and round.</summary>
internal sealed class StatementService(
    AppDbContext database,
    GameCommandRunner runner,
    GameActionGuard guard) : IStatementService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GameCommandResponse> SubmitAsync(
        Guid gameId,
        string userId,
        Guid idempotencyKey,
        StatementInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var phase = GameActionRules.ParsePhase(input.Phase);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "statement", gameId, input.ExpectedStateVersion, new
            {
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
                var limit = Math.Min(settings.TextLimits.Statement, InputRules.StatementMaxLength);
                var text = GameActionRules.RequireText(input.Text, limit, "Statement");

                var duplicate = await database.Statements.AnyAsync(statement =>
                    statement.GameId == game.Id
                    && statement.Round == game.Round
                    && statement.AuthorId == userId, token);
                if (duplicate)
                {
                    throw new ConflictException(DomainErrorCode.Duplicate);
                }

                var statement = new Statement
                {
                    Id = Guid.NewGuid(),
                    GameId = game.Id,
                    Round = game.Round,
                    AuthorId = userId,
                    Text = text,
                    CreatedAt = now
                };
                database.Statements.Add(statement);

                var payload = JsonSerializer.Serialize(new
                {
                    action = "statement",
                    statementId = statement.Id,
                    round = statement.Round,
                    authorUserId = userId,
                    text = statement.Text,
                    createdAt = statement.CreatedAt,
                    stateVersion = nextVersion
                }, JsonOptions);

                return new GameCommandChange(
                    new GameCommandResponse(StatusCodes.Status201Created, JsonSerializer.SerializeToElement(new
                    {
                        id = statement.Id,
                        round = statement.Round,
                        authorUserId = userId,
                        text = statement.Text,
                        createdAt = statement.CreatedAt,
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
        Game game, string userId, StatementInput input, Phase phase, DateTime now, CancellationToken cancellationToken)
    {
        await guard.RequireSuspectAsync(
            game, userId, input.Round, phase, input.ExpectedStateVersion, now, cancellationToken);
    }
}
