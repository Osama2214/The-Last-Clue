using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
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
            PublicClues(data),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            Trial(data),
            Investigation(data, null),
            Incidents(data, null));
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
            PublicClues(data),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            new DetectivePrivateViewDto(
                GameRole.Detective.ToString(),
                PrivateClues(data, clue => clue.Audience is ClueAudience.Public or ClueAudience.Detectives)),
            OwnVote(game, viewer),
            Trial(data),
            Investigation(data, viewer),
            Incidents(data, viewer));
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
            PublicClues(data),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            new SuspectPrivateViewDto(
                viewer.Role.ToString(),
                viewer.CharacterKey,
                Names(data).Apply(viewer.PrivateScript),
                OwnClues(data, viewer),
                CharacterName(data, viewer.CharacterKey)),
            Trial(data),
            Investigation(data, viewer),
            Incidents(data, viewer));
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
            PublicClues(data),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            new CriminalPrivateViewDto(
                viewer.Role.ToString(),
                viewer.CharacterKey ?? string.Empty,
                Names(data).Apply(viewer.PrivateScript),
                Names(data).Apply(data.Case is null ? string.Empty : CasePayloadParser.Parse(data.Case.PayloadJson)?.Solution),
                OwnClues(data, viewer),
                CharacterName(data, viewer.CharacterKey)),
            Trial(data),
            Investigation(data, viewer),
            Incidents(data, viewer));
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
            PublicClues(data),
            PublicStatements(game),
            PublicQuestions(game),
            PublicArrests(game),
            ArrestedPrivateView(data, viewer),
            Trial(data),
            Investigation(data, null),
            Incidents(data, null));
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

    /// <summary>The case's character names, in the case's language, by character key.</summary>
    private static Dictionary<string, string> CharacterNames(GameStateData data) =>
        (data.Case is null ? null : CasePayloadParser.Parse(data.Case.PayloadJson)?.Characters)?
            .Where(character => !string.IsNullOrWhiteSpace(character.Key) && !string.IsNullOrWhiteSpace(character.Name))
            .GroupBy(character => character.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Name, StringComparer.Ordinal)
        ?? new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Each character's place in the story (the case's public description), by key.</summary>
    private static Dictionary<string, string> CharacterRoles(GameStateData data) =>
        (data.Case is null ? null : CasePayloadParser.Parse(data.Case.PayloadJson)?.Characters)?
            .Where(character => !string.IsNullOrWhiteSpace(character.Key) && !string.IsNullOrWhiteSpace(character.RoleDescription))
            .GroupBy(character => character.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().RoleDescription, StringComparer.Ordinal)
        ?? new Dictionary<string, string>(StringComparer.Ordinal);

    private static string? CharacterName(GameStateData data, string? characterKey) =>
        characterKey is not null && CharacterNames(data).TryGetValue(characterKey, out var name) ? name : null;

    private static string Briefing(GameStateData data) =>
        Names(data).Apply(data.Case is null ? string.Empty : CasePayloadParser.Parse(data.Case.PayloadJson)?.Briefing);

    /// <summary>The story told with the players' own names in place of the characters'.</summary>
    private static CaseNames Names(GameStateData data)
    {
        if (data.Case is null) return CaseNames.None;
        var users = data.Users
            .GroupBy(user => user.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().DisplayName, StringComparer.Ordinal);
        return CaseNames.For(
            CasePayloadParser.Parse(data.Case.PayloadJson),
            data.Game.Players.Select(player => (player.CharacterKey, users.GetValueOrDefault(player.UserId))));
    }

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
        var names = CharacterNames(data);
        var roles = CharacterRoles(data);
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
                    player.IsActive && player.DepartedAt is null,
                    player.CharacterKey is not null && names.TryGetValue(player.CharacterKey, out var characterName) ? characterName : null,
                    player.CharacterKey is not null && roles.TryGetValue(player.CharacterKey, out var characterRole) ? characterRole : null);
            })
            .ToArray();
    }

    private static IReadOnlyList<PublicClueDto> PublicClues(GameStateData data)
    {
        var names = Names(data);
        return data.Game.Clues
            .Where(clue => clue.Audience == ClueAudience.Public && clue.ReleasedAt is not null)
            .OrderBy(clue => clue.Round)
            .ThenBy(clue => clue.ClueKey, StringComparer.Ordinal)
            .Select(clue => new PublicClueDto(clue.ClueKey, clue.Round, names.Apply(clue.Body), clue.ReleasedAt))
            .ToArray();
    }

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

    /// <summary>The current round's trial, or the last one while its verdict is still on the board.</summary>
    private static TrialDto? Trial(GameStateData data)
    {
        var game = data.Game;
        var trial = game.Trials.FirstOrDefault(candidate => candidate.Round == game.Round);
        if (trial is null) return null;

        var names = Names(data);
        var clues = game.Clues
            .Where(clue => clue.ReleasedAt is not null)
            .GroupBy(clue => clue.ClueKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var evidence = TrialRules.Evidence(trial)
            .Where(clues.ContainsKey)
            .Select(key => new TrialEvidenceDto(key, clues[key].Round, names.Apply(clues[key].Body)))
            .ToArray();
        var voters = TrialRules.Voters(game, trial).Select(player => player.UserId).ToArray();
        var voted = TrialRules.Ballots(trial).Select(ballot => ballot.VoterId).Distinct(StringComparer.Ordinal).ToArray();
        var closed = trial.Stage == TrialStage.Closed;
        return new TrialDto(
            trial.Round,
            trial.TargetId,
            trial.Stage.ToString(),
            evidence,
            trial.Reason,
            TrialRules.Notes(trial)
                .Select(note => new TrialNoteDto(note.AuthorId, note.Text, note.IsDefense, note.At))
                .ToArray(),
            voters,
            voted,
            TrialRules.DetectiveVotes(game),
            closed ? trial.Guilty : null,
            closed ? trial.GuiltyVotes : 0,
            closed ? trial.InnocentVotes : 0);
    }

    /// <summary>
    /// The investigation as this viewer may see it. Results come from the case on read, with the
    /// players' names in place of the characters'. A null viewer gets the public log only.
    /// </summary>
    private static InvestigationDto Investigation(GameStateData data, GamePlayer? viewer)
    {
        var game = data.Game;
        var names = Names(data);
        var payload = data.Case is null ? null : CasePayloadParser.Parse(data.Case.PayloadJson);
        var released = game.Clues.Where(clue => clue.ReleasedAt is not null).ToArray();
        var moves = game.Investigations.OrderBy(move => move.At).ToArray();

        var log = moves
            .Where(move => InvestigationKinds.Detective.Contains(move.Kind)
                || move.Kind is InvestigationKinds.Doubt or InvestigationKinds.Tip
                || move.Kind == InvestigationKinds.Ability(CaseAbilityKinds.Testify))
            .Select(move =>
            {
                var anonymous = move.Kind is InvestigationKinds.Doubt or InvestigationKinds.Tip;
                var text = move.Kind == InvestigationKinds.Tip
                    ? move.Text
                    : move.Kind == InvestigationKinds.Ability(CaseAbilityKinds.Testify)
                        ? names.Apply(released.FirstOrDefault(clue => clue.ClueKey == move.Subject)?.Body)
                        : null;
                return new InvestigationLogDto(
                    move.Kind, move.Round, anonymous ? null : move.ActorId, move.Subject, move.TargetId, text, move.At);
            })
            .ToArray();
        var disputed = InvestigationRules.Disputed(game).Order(StringComparer.Ordinal).ToArray();
        var verified = InvestigationRules.Examined(game).Order(StringComparer.Ordinal).ToArray();

        if (viewer is null || viewer.IsArrested || viewer.DepartedAt is not null || payload is null)
            return new InvestigationDto(log, disputed, verified, []);

        InvestigationFindingDto Finding(GameInvestigation move)
        {
            var kind = move.Kind.StartsWith(InvestigationKinds.AbilityPrefix, StringComparison.Ordinal)
                ? move.Kind[InvestigationKinds.AbilityPrefix.Length..]
                : move.Kind;
            string? text = kind switch
            {
                InvestigationKinds.Examine => payload.Clues.FirstOrDefault(clue => clue.Key == move.Subject)?.Detail,
                InvestigationKinds.Link => InvestigationRules.Contradiction(payload, move.Subject)?.Reveal,
                InvestigationKinds.Timeline => InvestigationRules.TimelineAt(payload, move.Subject) is { } events
                    ? string.Join("\n", events)
                    : null,
                _ => null
            };
            return new InvestigationFindingDto(kind, move.Round, move.Subject, move.Found, names.Apply(text), move.At);
        }

        if (viewer.Role == GameRole.Detective)
        {
            var examined = InvestigationRules.Examined(game);
            var details = payload.Clues.Where(clue => clue.Detail is not null).Select(clue => clue.Key).ToHashSet(StringComparer.Ordinal);
            var examinable = released
                .Where(clue => clue.Audience is ClueAudience.Public or ClueAudience.Detectives)
                .Where(clue => !examined.Contains(clue.ClueKey) && (details.Contains(clue.ClueKey) || disputed.Contains(clue.ClueKey)))
                .Select(clue => clue.ClueKey)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var checkedTimes = moves.Where(move => move.Kind == InvestigationKinds.Timeline).Select(move => move.Subject).ToHashSet(StringComparer.Ordinal);
            return new InvestigationDto(
                log, disputed, verified,
                moves.Where(move => InvestigationKinds.Detective.Contains(move.Kind)).Select(Finding).ToArray(),
                InvestigationRules.DetectiveMovesLeft(game, viewer.UserId),
                InvestigationRules.DetectiveMovesThisRound(game),
                examinable,
                InvestigationRules.Times(payload).Where(time => !checkedTimes.Contains(time)).ToArray());
        }

        var ability = InvestigationRules.Ability(payload, viewer.CharacterKey);
        var own = InvestigationRules.By(game, viewer.UserId)
            .Where(move => move.Kind == InvestigationKinds.Ability(CaseAbilityKinds.Examine)
                || move.Kind == InvestigationKinds.Ability(CaseAbilityKinds.Timeline))
            .OrderBy(move => move.At)
            .Select(Finding)
            .ToArray();
        var isCriminal = viewer.Role == GameRole.Criminal;
        return new InvestigationDto(
            log, disputed, verified, own,
            Examinable: ability?.Kind == CaseAbilityKinds.Examine
                ? released.Where(clue => clue.Audience == ClueAudience.Public).Select(clue => clue.ClueKey).Distinct(StringComparer.Ordinal).ToArray()
                : null,
            Times: ability?.Kind == CaseAbilityKinds.Timeline ? InvestigationRules.Times(payload) : null,
            Ability: ability is null
                ? null
                : new InvestigationAbilityDto(ability.Kind, ability.Name, InvestigationRules.AbilityUsed(game, viewer.UserId)),
            DoubtUsed: isCriminal ? InvestigationRules.Used(game, viewer.UserId, InvestigationKinds.Doubt) : null,
            TipUsed: isCriminal ? InvestigationRules.Used(game, viewer.UserId, InvestigationKinds.Tip) : null);
    }

    /// <summary>The random events so far, oldest first, with the players' names in the text.</summary>
    private static IReadOnlyList<IncidentDto> Incidents(GameStateData data, GamePlayer? viewer)
    {
        var payload = data.Case is null ? null : CasePayloadParser.Parse(data.Case.PayloadJson);
        var names = Names(data);
        return data.Game.Incidents
            .OrderBy(incident => incident.At)
            .Select(incident =>
            {
                var text = payload?.Events?.FirstOrDefault(entry => entry.Key == incident.EventKey)?.Text;
                var hidden = incident.Kind == CaseEventKinds.Message
                    && !string.Equals(incident.RecipientId, viewer?.UserId, StringComparison.Ordinal);
                return new IncidentDto(
                    incident.EventKey, incident.Kind, incident.Round,
                    hidden ? null : names.Apply(text), incident.RecipientId, incident.At);
            })
            .ToArray();
    }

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

        var names = Names(data);
        return data.Game.Clues
            .Where(clue => clue.ReleasedAt is not null && audience(clue))
            .Where(clue => clue.Audience == ClueAudience.Public || recipientClueIds.Contains(clue.Id))
            .OrderBy(clue => clue.Round)
            .ThenBy(clue => clue.ClueKey, StringComparer.Ordinal)
            .Select(clue => new PrivateClueDto(
                clue.ClueKey, clue.Round, clue.Audience.ToString(), names.Apply(clue.Body), clue.ReleasedAt))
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
            Names(data).Apply(viewer.PrivateScript),
            OwnClues(data, viewer),
            CharacterName(data, viewer.CharacterKey));
    }

    private static IReadOnlyList<PrivateClueDto> OwnClues(GameStateData data, GamePlayer viewer) =>
        PrivateClues(data, clue =>
            clue.Audience == ClueAudience.Public
            || (clue.Audience == ClueAudience.Character
                && string.Equals(clue.CharacterKey, viewer.CharacterKey, StringComparison.Ordinal)));
}


