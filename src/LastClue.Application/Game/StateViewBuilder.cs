using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Interfaces;

namespace LastClue.Application.GameState;

/// <summary>
/// Builds the role-scoped DTOs. Every method copies only the fields its audience may see;
/// there is no shared "full" model that a caller could serialize by mistake.
/// </summary>
public sealed class StateViewBuilder : IStateViewBuilder
{
    public PublicStateDto BuildPublic(GameStateData data, DateTime serverUtc)
    {
        var game = data.Game;
        return new PublicStateDto(
            game.Id,
            game.Status.ToString(),
            game.Round,
            game.Phase.ToString(),
            game.StateVersion,
            serverUtc,
            game.PhaseEndsAt,
            game.PauseStartedAt is not null,
            RemainingAccusations(game),
            data.Language,
            Briefing(data),
            PublicPlayers(data),
            PublicClues(game),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game));
    }

    public DetectiveViewDto BuildDetective(GameStateData data, GamePlayer viewer, DateTime serverUtc)
    {
        var game = data.Game;
        return new DetectiveViewDto(
            game.Id,
            game.Status.ToString(),
            game.Round,
            game.Phase.ToString(),
            game.StateVersion,
            serverUtc,
            game.PhaseEndsAt,
            game.PauseStartedAt is not null,
            RemainingAccusations(game),
            data.Language,
            Briefing(data),
            PublicPlayers(data),
            PublicClues(game),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            new DetectivePrivateViewDto(
                GameRole.Detective.ToString(),
                PrivateClues(game, clue => clue.Audience is ClueAudience.Public or ClueAudience.Detectives)));
    }

    public SuspectViewDto BuildSuspect(GameStateData data, GamePlayer viewer, DateTime serverUtc)
    {
        var game = data.Game;
        return new SuspectViewDto(
            game.Id,
            game.Status.ToString(),
            game.Round,
            game.Phase.ToString(),
            game.StateVersion,
            serverUtc,
            game.PhaseEndsAt,
            game.PauseStartedAt is not null,
            RemainingAccusations(game),
            data.Language,
            Briefing(data),
            PublicPlayers(data),
            PublicClues(game),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            new SuspectPrivateViewDto(
                viewer.Role.ToString(),
                viewer.CharacterKey,
                viewer.PrivateScript,
                OwnClues(game, viewer)));
    }

    public CriminalViewDto BuildCriminal(GameStateData data, GamePlayer viewer, DateTime serverUtc)
    {
        var game = data.Game;
        return new CriminalViewDto(
            game.Id,
            game.Status.ToString(),
            game.Round,
            game.Phase.ToString(),
            game.StateVersion,
            serverUtc,
            game.PhaseEndsAt,
            game.PauseStartedAt is not null,
            RemainingAccusations(game),
            data.Language,
            Briefing(data),
            PublicPlayers(data),
            PublicClues(game),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            new CriminalPrivateViewDto(
                viewer.Role.ToString(),
                viewer.CharacterKey ?? string.Empty,
                viewer.PrivateScript,
                data.Case is null ? string.Empty : CasePayloadParser.Parse(data.Case.PayloadJson)?.Solution ?? string.Empty,
                OwnClues(game, viewer)));
    }

    public SpectatorStateDto BuildSpectator(GameStateData data, GamePlayer? viewer, DateTime serverUtc)
    {
        var game = data.Game;
        return new SpectatorStateDto(
            game.Id,
            game.Status.ToString(),
            game.Round,
            game.Phase.ToString(),
            game.StateVersion,
            serverUtc,
            game.PhaseEndsAt,
            game.PauseStartedAt is not null,
            RemainingAccusations(game),
            data.Language,
            Briefing(data),
            PublicPlayers(data),
            PublicClues(game),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            viewer is null ? null : new SuspectPrivateViewDto(
                viewer.Role.ToString(),
                viewer.CharacterKey,
                viewer.PrivateScript,
                OwnClues(game, viewer)));
    }

    public AdminGameStatusDto BuildAdmin(GameStateData data, DateTime serverUtc)
    {
        var game = data.Game;
        return new AdminGameStatusDto(
            game.Id,
            game.RoomId,
            game.Status.ToString(),
            game.Round,
            game.Phase.ToString(),
            game.StateVersion,
            serverUtc,
            game.CreatedAt,
            game.Players.Count,
            game.Players.Count(player => player.Role == GameRole.Detective),
            data.Case?.Source.ToString(),
            data.Case?.CaseVariantId,
            game.IsRunning,
            game.CompletedAt,
            game.CancellationReason);
    }

    private static string Briefing(GameStateData data) =>
        data.Case is null ? string.Empty : CasePayloadParser.Parse(data.Case.PayloadJson)?.Briefing ?? string.Empty;

    private static int RemainingAccusations(Game game) =>
        Math.Max(0, GameRules.MaximumAccusations - game.AccusationsUsed);

    private static IReadOnlyList<PublicPlayerDto> PublicPlayers(GameStateData data)
    {
        var users = data.Users.ToDictionary(user => user.Id, StringComparer.Ordinal);
        return data.Game.Players
            .OrderBy(player => player.Role == GameRole.Detective ? 0 : 1)
            .ThenBy(player => player.UserId, StringComparer.Ordinal)
            .Select(player =>
            {
                users.TryGetValue(player.UserId, out var user);
                var revealedInnocent = data.Game.Arrests.Any(arrest =>
                    arrest.TargetId == player.UserId && !arrest.IsCriminal);
                return new PublicPlayerDto(
                    player.UserId,
                    user?.DisplayName,
                    user?.AvatarSeed,
                    player.CharacterKey,
                    player.Role == GameRole.Detective,
                    player.IsArrested,
                    revealedInnocent,
                    player.IsActive && player.DepartedAt is null);
            })
            .ToArray();
    }

    private static IReadOnlyList<PublicClueDto> PublicClues(Game game) =>
        game.Clues
            .Where(clue => clue.Audience == ClueAudience.Public && clue.ReleasedAt is not null)
            .OrderBy(clue => clue.Round)
            .ThenBy(clue => clue.ClueKey, StringComparer.Ordinal)
            .Select(clue => new PublicClueDto(clue.ClueKey, clue.Round, clue.Body, clue.ReleasedAt))
            .ToArray();

    private static IReadOnlyList<PublicStatementDto> PublicStatements(Game game) =>
        game.Statements
            .OrderBy(statement => statement.Round)
            .ThenBy(statement => statement.CreatedAt)
            .Select(statement => new PublicStatementDto(
                statement.Id, statement.Round, statement.AuthorId, statement.Text, statement.CreatedAt))
            .ToArray();

    private static IReadOnlyList<PublicQuestionDto> PublicQuestions(Game game) =>
        game.Questions
            .OrderBy(question => question.Round)
            .ThenBy(question => question.AskedAt)
            .Select(question => new PublicQuestionDto(
                question.Id, question.Round, question.DetectiveId, question.TargetId,
                question.Text, question.AnswerText, question.AskedAt, question.AnsweredAt))
            .ToArray();

    private static IReadOnlyList<PublicArrestDto> PublicArrests(Game game) =>
        game.Arrests
            .OrderBy(arrest => arrest.Round)
            .Select(arrest => new PublicArrestDto(
                arrest.Round, arrest.TargetId, !arrest.IsCriminal, arrest.ArrestedAt))
            .ToArray();

    private static IReadOnlyList<PrivateClueDto> PrivateClues(
        Game game, Func<GameClue, bool> audience) =>
        game.Clues
            .Where(clue => clue.ReleasedAt is not null && audience(clue))
            .OrderBy(clue => clue.Round)
            .ThenBy(clue => clue.ClueKey, StringComparer.Ordinal)
            .Select(clue => new PrivateClueDto(
                clue.ClueKey, clue.Round, clue.Audience.ToString(), clue.Body, clue.ReleasedAt))
            .ToArray();

    private static IReadOnlyList<PrivateClueDto> OwnClues(Game game, GamePlayer viewer) =>
        PrivateClues(game, clue =>
            clue.Audience == ClueAudience.Public
            || (clue.Audience == ClueAudience.Character
                && string.Equals(clue.CharacterKey, viewer.CharacterKey, StringComparison.Ordinal)));
}
