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
                PrivateClues(data, clue => clue.Audience is ClueAudience.Public or ClueAudience.Detectives)),
            OwnVote(game, viewer));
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
                OwnClues(data, viewer)));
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
                OwnClues(data, viewer)));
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
            ArrestedPrivateView(data, viewer));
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

    /// <summary>The caller's own current-round vote. It is never included for another player.</summary>
    private static PublicVoteDto? OwnVote(Game game, GamePlayer viewer)
    {
        var vote = game.Votes
            .Where(candidate => candidate.Round == game.Round
                && string.Equals(candidate.DetectiveId, viewer.UserId, StringComparison.Ordinal))
            .OrderByDescending(candidate => candidate.SubmittedAt)
            .FirstOrDefault();

        return vote is null
            ? null
            : new PublicVoteDto(vote.Round, vote.TargetId, vote.SubmittedAt);
    }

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
            .Select(question =>
            {
                // A question becomes final when its round's Questioning phase has ended.
                var questioningEnded = question.Round < game.Round
                    || (question.Round == game.Round && game.Phase > Phase.Questioning);
                return new PublicQuestionDto(
                    question.Id, question.Round, question.DetectiveId, question.TargetId,
                    question.Text, question.AnswerText, question.AskedAt, question.AnsweredAt,
                    question.AnswerText is null && questioningEnded);
            })
            .ToArray();

    private static IReadOnlyList<PublicArrestDto> PublicArrests(Game game) =>
        game.Arrests
            .OrderBy(arrest => arrest.Round)
            .Select(arrest => new PublicArrestDto(
                arrest.Round, arrest.TargetId, !arrest.IsCriminal, arrest.ArrestedAt))
            .ToArray();

    private static IReadOnlyList<PrivateClueDto> PrivateClues(
        GameStateData data, Func<GameClue, bool> audience)
    {
        var recipientClueIds = data.Recipients
            .Select(recipient => recipient.ClueId)
            .ToHashSet();

        return data.Game.Clues
            .Where(clue => clue.ReleasedAt is not null && audience(clue))
            .Where(clue => clue.Audience == ClueAudience.Public || recipientClueIds.Contains(clue.Id))
            .OrderBy(clue => clue.Round)
            .ThenBy(clue => clue.ClueKey, StringComparer.Ordinal)
            .Select(clue => new PrivateClueDto(
                clue.ClueKey, clue.Round, clue.Audience.ToString(), clue.Body, clue.ReleasedAt))
            .ToArray();
    }

    /// <summary>
    /// An arrested player keeps a read-only copy of their own script and clues so they can
    /// follow the rest of the game. It never carries the solution or another player's data.
    /// </summary>
    private static SuspectPrivateViewDto? ArrestedPrivateView(GameStateData data, GamePlayer? viewer)
    {
        if (viewer is null || !viewer.IsArrested || viewer.DepartedAt is not null)
            return null;

        return new SuspectPrivateViewDto(
            viewer.Role.ToString(),
            viewer.CharacterKey,
            viewer.PrivateScript,
            OwnClues(data, viewer));
    }

    private static IReadOnlyList<PrivateClueDto> OwnClues(GameStateData data, GamePlayer viewer) =>
        PrivateClues(data, clue =>
            clue.Audience == ClueAudience.Public
            || (clue.Audience == ClueAudience.Character
                && string.Equals(clue.CharacterKey, viewer.CharacterKey, StringComparison.Ordinal)));
}


