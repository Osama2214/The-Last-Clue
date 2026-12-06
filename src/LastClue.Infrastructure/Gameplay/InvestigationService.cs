using System.Globalization;
using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Commands;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Security;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Runs one investigation move under the game lock: a detective's examine, link or timeline
/// check, the criminal's doubt or anonymous tip, or a suspect's character ability. Every limit is
/// checked against the stored moves in the same transaction, so a double click cannot spend twice.
/// </summary>
internal sealed class InvestigationService(
    AppDbContext database,
    GameCommandRunner runner,
    IGameAuthorization authorization) : IInvestigationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<GameCommandResponse> ActAsync(
        Guid gameId, string userId, Guid idempotencyKey, InvestigationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var request = GameCommandRequest.Create(
            userId, idempotencyKey, "investigation", gameId, input.ExpectedStateVersion, new
            {
                kind = input.Kind,
                clueKey = input.ClueKey,
                secondClueKey = input.SecondClueKey,
                time = input.Time,
                targetUserId = input.TargetUserId,
                text = input.Text,
                round = input.Round,
                expectedStateVersion = input.ExpectedStateVersion
            });

        return await runner.ExecuteGameActionAsync(
            request,
            (game, _) => RequireInPlay(game, userId),
            (game, now, token) => GuardAsync(game, userId, input, now, token),
            async (game, now, nextVersion, token) =>
            {
                var player = game.Players.Single(candidate => candidate.UserId == userId);
                var payload = CasePayloadParser.Parse(await database.GameCases
                    .Where(gameCase => gameCase.GameId == game.Id)
                    .Select(gameCase => gameCase.PayloadJson)
                    .SingleOrDefaultAsync(token));
                var released = await database.GameClues
                    .Where(clue => clue.GameId == game.Id && clue.ReleasedAt != null)
                    .ToListAsync(token);

                var move = new GameInvestigation
                {
                    Id = Guid.NewGuid(),
                    GameId = game.Id,
                    Round = game.Round,
                    ActorId = userId,
                    At = now
                };

                switch ((input.Kind ?? string.Empty).Trim().ToLowerInvariant())
                {
                    case InvestigationKinds.Examine:
                        RequireRole(player, GameRole.Detective);
                        RequireDetectiveMove(game, userId);
                        move.Kind = InvestigationKinds.Examine;
                        move.Subject = DetectiveClue(released, input.ClueKey).ClueKey;
                        if (InvestigationRules.Examined(game).Contains(move.Subject))
                            throw new ConflictException(DomainErrorCode.Duplicate);
                        move.Found = Detail(payload, move.Subject) is not null;
                        break;

                    case InvestigationKinds.Link:
                        RequireRole(player, GameRole.Detective);
                        RequireDetectiveMove(game, userId);
                        var first = DetectiveClue(released, input.ClueKey).ClueKey;
                        var second = DetectiveClue(released, input.SecondClueKey).ClueKey;
                        if (first == second)
                            throw new ValidationException("Pick two different clues.");
                        move.Kind = InvestigationKinds.Link;
                        move.Subject = InvestigationRules.LinkSubject(first, second);
                        if (game.Investigations.Any(candidate =>
                                candidate.Kind == InvestigationKinds.Link && candidate.Subject == move.Subject))
                            throw new ConflictException(DomainErrorCode.Duplicate);
                        move.Found = InvestigationRules.Contradiction(payload, move.Subject) is not null;
                        break;

                    case InvestigationKinds.Timeline:
                        RequireRole(player, GameRole.Detective);
                        RequireDetectiveMove(game, userId);
                        move.Kind = InvestigationKinds.Timeline;
                        move.Subject = Time(payload, input.Time);
                        if (game.Investigations.Any(candidate =>
                                candidate.Kind == InvestigationKinds.Timeline && candidate.Subject == move.Subject))
                            throw new ConflictException(DomainErrorCode.Duplicate);
                        move.Found = InvestigationRules.TimelineAt(payload!, move.Subject) is not null;
                        break;

                    case InvestigationKinds.Doubt:
                        RequireRole(player, GameRole.Criminal);
                        if (InvestigationRules.Used(game, userId, InvestigationKinds.Doubt))
                            throw new ConflictException(DomainErrorCode.Duplicate);
                        move.Kind = InvestigationKinds.Doubt;
                        move.Subject = PublicClue(released, input.ClueKey).ClueKey;
                        if (InvestigationRules.Examined(game).Contains(move.Subject))
                            throw new ValidationException("The detectives have already verified this clue.");
                        move.Found = true;
                        break;

                    case InvestigationKinds.Tip:
                        RequireRole(player, GameRole.Criminal);
                        if (InvestigationRules.Used(game, userId, InvestigationKinds.Tip))
                            throw new ConflictException(DomainErrorCode.Duplicate);
                        var target = game.Players.SingleOrDefault(candidate =>
                                string.Equals(candidate.UserId, input.TargetUserId, StringComparison.Ordinal))
                            ?? throw new ValidationException("Select an active suspect.");
                        if (target.Role == GameRole.Detective || target.UserId == userId
                            || !target.IsActive || target.IsArrested || target.DepartedAt is not null)
                            throw new ValidationException("Select an active suspect.");
                        move.Kind = InvestigationKinds.Tip;
                        move.TargetId = target.UserId;
                        move.Text = GameActionRules.RequireText(input.Text, InvestigationRules.TipMaxLength, "Tip");
                        move.Found = true;
                        break;

                    case "ability":
                        if (player.Role == GameRole.Detective)
                            throw new ForbiddenException();
                        var ability = InvestigationRules.Ability(payload, player.CharacterKey)
                            ?? throw new ForbiddenException();
                        if (InvestigationRules.AbilityUsed(game, userId))
                            throw new ConflictException(DomainErrorCode.Duplicate);
                        move.Kind = InvestigationKinds.Ability(ability.Kind);
                        switch (ability.Kind)
                        {
                            case CaseAbilityKinds.Examine:
                                move.Subject = PublicClue(released, input.ClueKey).ClueKey;
                                move.Found = Detail(payload, move.Subject) is not null;
                                break;
                            case CaseAbilityKinds.Timeline:
                                move.Subject = Time(payload, input.Time);
                                move.Found = InvestigationRules.TimelineAt(payload!, move.Subject) is not null;
                                break;
                            case CaseAbilityKinds.Testify:
                                var own = released.SingleOrDefault(clue => clue.ClueKey == input.ClueKey
                                        && clue.Audience == ClueAudience.Character
                                        && string.Equals(clue.CharacterKey, player.CharacterKey, StringComparison.Ordinal))
                                    ?? throw new ValidationException("Pick one of your own clues.");
                                move.Subject = own.ClueKey;
                                move.Found = true;
                                break;
                            default:
                                throw new ForbiddenException();
                        }

                        break;

                    default:
                        throw new ValidationException("The investigation move is invalid.");
                }

                database.GameInvestigations.Add(move);
                if (!game.Investigations.Contains(move))
                    game.Investigations.Add(move);

                return new GameCommandChange(
                    new GameCommandResponse(StatusCodes.Status201Created, JsonSerializer.SerializeToElement(new
                    {
                        kind = move.Kind,
                        found = move.Found,
                        stateVersion = nextVersion
                    }, JsonOptions)),
                    [new OutboxMessage
                    {
                        Audience = OutboxAudience.Public,
                        EventType = GameEvents.PublicActionAdded,
                        PayloadJson = JsonSerializer.Serialize(new
                        {
                            action = "investigation",
                            gameId = game.Id,
                            round = game.Round,
                            stateVersion = nextVersion
                        }, JsonOptions)
                    }]);
            },
            cancellationToken);
    }

    private static string? Detail(CasePayload? payload, string clueKey) =>
        payload?.Clues?.FirstOrDefault(clue => clue.Key == clueKey)?.Detail;

    private static void RequireRole(GamePlayer player, GameRole role)
    {
        if (player.Role != role) throw new ForbiddenException();
    }

    private static void RequireDetectiveMove(Game game, string userId)
    {
        if (InvestigationRules.DetectiveMovesLeft(game, userId) == 0)
            throw new ConflictException(DomainErrorCode.Duplicate);
    }

    /// <summary>A released clue a detective can see.</summary>
    private static GameClue DetectiveClue(IEnumerable<GameClue> released, string? key) =>
        released.FirstOrDefault(clue => clue.ClueKey == key
            && clue.Audience is ClueAudience.Public or ClueAudience.Detectives)
        ?? throw new ValidationException("Pick a clue you have seen.");

    /// <summary>A released clue everyone can see.</summary>
    private static GameClue PublicClue(IEnumerable<GameClue> released, string? key) =>
        released.FirstOrDefault(clue => clue.ClueKey == key && clue.Audience == ClueAudience.Public)
        ?? throw new ValidationException("Pick a clue you have seen.");

    private static string Time(CasePayload? payload, string? time)
    {
        var value = (time ?? string.Empty).Trim();
        if (payload is null || !TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || !InvestigationRules.Times(payload).Contains(value))
            throw new ValidationException("Pick a time from the record.");
        return value;
    }

    private static Task RequireInPlay(Game game, string userId)
    {
        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();
        if (!player.IsActive || player.IsArrested || player.DepartedAt is not null)
            throw new ForbiddenException();
        return Task.CompletedTask;
    }

    private async Task GuardAsync(Game game, string userId, InvestigationInput input, DateTime now, CancellationToken cancellationToken)
    {
        await authorization.RequirePlayerAccountAsync(userId, cancellationToken);
        var player = authorization.RequireMember(game, userId);
        authorization.RequireActive(game, player);
        authorization.RequireNotPaused(game);

        if (game.Status != GameStatus.Active || game.Phase == Phase.Briefing || game.Round != input.Round)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        if (game.PhaseEndsAt is not { } deadline || now >= deadline)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
        if (input.ExpectedStateVersion > game.StateVersion)
            throw new ConflictException(DomainErrorCode.PhaseChanged, game.StateVersion);
    }
}
