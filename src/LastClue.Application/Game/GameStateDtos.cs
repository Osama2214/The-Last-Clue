using System.Text.Json.Serialization;
using LastClue.Application.Domain;
using LastClue.Application.Interfaces;

namespace LastClue.Application.GameState;

/// <summary>One public player row. It never carries a criminal flag.</summary>
public sealed record PublicPlayerDto(
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("avatarSeed")] string? AvatarSeed,
    [property: JsonPropertyName("characterKey")] string? CharacterKey,
    [property: JsonPropertyName("isDetective")] bool IsDetective,
    [property: JsonPropertyName("isArrested")] bool IsArrested,
    [property: JsonPropertyName("isRevealedInnocent")] bool IsRevealedInnocent,
    [property: JsonPropertyName("isActive")] bool IsActive,
    [property: JsonPropertyName("characterName")] string? CharacterName = null,
    [property: JsonPropertyName("characterRole")] string? CharacterRole = null);

/// <summary>A public clue that has already been released.</summary>
public sealed record PublicClueDto(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("releasedAt")] DateTime? ReleasedAt);

/// <summary>A public statement.</summary>
public sealed record PublicStatementDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("authorUserId")] string AuthorUserId,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("createdAt")] DateTime CreatedAt);

/// <summary>A public question and its target-owned answer.</summary>
public sealed record PublicQuestionDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("detectiveUserId")] string DetectiveUserId,
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("answerText")] string? AnswerText,
    [property: JsonPropertyName("askedAt")] DateTime AskedAt,
    [property: JsonPropertyName("answeredAt")] DateTime? AnsweredAt,
    [property: JsonPropertyName("isUnanswered")] bool IsUnanswered);

/// <summary>A public arrest. The arrested player's innocence is public; the criminal answer stays in the result view.</summary>
public sealed record PublicArrestDto(
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("isInnocentRevealed")] bool IsInnocentRevealed,
    [property: JsonPropertyName("arrestedAt")] DateTime ArrestedAt);

/// <summary>The caller's own vote for the current round. It is only present in the detective view.</summary>
public sealed record PublicVoteDto(
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("submittedAt")] DateTime SubmittedAt);

/// <summary>
/// The public board shared by every audience. No private script, solution or criminal
/// identity is present here, so it is safe to return to spectators and non-detective roles.
/// </summary>
public sealed record PublicStateDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("phaseEndsAt")] DateTime? PhaseEndsAt,
    [property: JsonPropertyName("isPaused")] bool IsPaused,
    [property: JsonPropertyName("accusationsRemaining")] int AccusationsRemaining,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("briefing")] string Briefing,
    [property: JsonPropertyName("publicPlayers")] IReadOnlyList<PublicPlayerDto> PublicPlayers,
    [property: JsonPropertyName("publicClues")] IReadOnlyList<PublicClueDto> PublicClues,
    [property: JsonPropertyName("statements")] IReadOnlyList<PublicStatementDto> Statements,
    [property: JsonPropertyName("questions")] IReadOnlyList<PublicQuestionDto> Questions,
    [property: JsonPropertyName("arrests")] IReadOnlyList<PublicArrestDto> Arrests,
    [property: JsonPropertyName("trial")] TrialDto? Trial = null,
    [property: JsonPropertyName("investigation")] InvestigationDto? Investigation = null,
    [property: JsonPropertyName("incidents")] IReadOnlyList<IncidentDto>? Incidents = null);

/// <summary>A private clue released to the caller.</summary>
public sealed record PrivateClueDto(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("audience")] string Audience,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("releasedAt")] DateTime? ReleasedAt);

/// <summary>The detective's private view: only clues, never a suspect script.</summary>
public sealed record DetectivePrivateViewDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("clues")] IReadOnlyList<PrivateClueDto> Clues);

/// <summary>The innocent suspect's private view: own script and own released clues.</summary>
public sealed record SuspectPrivateViewDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("characterKey")] string? CharacterKey,
    [property: JsonPropertyName("script")] string Script,
    [property: JsonPropertyName("clues")] IReadOnlyList<PrivateClueDto> Clues,
    [property: JsonPropertyName("characterName")] string? CharacterName = null);

/// <summary>The criminal's private view: own script, own truth and own released clues.</summary>
public sealed record CriminalPrivateViewDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("characterKey")] string CharacterKey,
    [property: JsonPropertyName("script")] string Script,
    [property: JsonPropertyName("solution")] string Solution,
    [property: JsonPropertyName("clues")] IReadOnlyList<PrivateClueDto> Clues,
    [property: JsonPropertyName("characterName")] string? CharacterName = null);

/// <summary>Detective response: the public board plus detective-only clues.</summary>
public sealed record DetectiveViewDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("phaseEndsAt")] DateTime? PhaseEndsAt,
    [property: JsonPropertyName("isPaused")] bool IsPaused,
    [property: JsonPropertyName("accusationsRemaining")] int AccusationsRemaining,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("briefing")] string Briefing,
    [property: JsonPropertyName("publicPlayers")] IReadOnlyList<PublicPlayerDto> PublicPlayers,
    [property: JsonPropertyName("publicClues")] IReadOnlyList<PublicClueDto> PublicClues,
    [property: JsonPropertyName("statements")] IReadOnlyList<PublicStatementDto> Statements,
    [property: JsonPropertyName("questions")] IReadOnlyList<PublicQuestionDto> Questions,
    [property: JsonPropertyName("arrests")] IReadOnlyList<PublicArrestDto> Arrests,
    [property: JsonPropertyName("myPrivateView")] DetectivePrivateViewDto MyPrivateView,
    [property: JsonPropertyName("myVote")] PublicVoteDto? MyVote,
    [property: JsonPropertyName("trial")] TrialDto? Trial = null,
    [property: JsonPropertyName("investigation")] InvestigationDto? Investigation = null,
    [property: JsonPropertyName("incidents")] IReadOnlyList<IncidentDto>? Incidents = null);

/// <summary>Innocent suspect response: the public board plus the caller's own script and clues.</summary>
public sealed record SuspectViewDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("phaseEndsAt")] DateTime? PhaseEndsAt,
    [property: JsonPropertyName("isPaused")] bool IsPaused,
    [property: JsonPropertyName("accusationsRemaining")] int AccusationsRemaining,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("briefing")] string Briefing,
    [property: JsonPropertyName("publicPlayers")] IReadOnlyList<PublicPlayerDto> PublicPlayers,
    [property: JsonPropertyName("publicClues")] IReadOnlyList<PublicClueDto> PublicClues,
    [property: JsonPropertyName("statements")] IReadOnlyList<PublicStatementDto> Statements,
    [property: JsonPropertyName("questions")] IReadOnlyList<PublicQuestionDto> Questions,
    [property: JsonPropertyName("arrests")] IReadOnlyList<PublicArrestDto> Arrests,
    [property: JsonPropertyName("myPrivateView")] SuspectPrivateViewDto MyPrivateView,
    [property: JsonPropertyName("trial")] TrialDto? Trial = null,
    [property: JsonPropertyName("investigation")] InvestigationDto? Investigation = null,
    [property: JsonPropertyName("incidents")] IReadOnlyList<IncidentDto>? Incidents = null);

/// <summary>Criminal response: the public board plus the caller's own truth and clues.</summary>
public sealed record CriminalViewDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("phaseEndsAt")] DateTime? PhaseEndsAt,
    [property: JsonPropertyName("isPaused")] bool IsPaused,
    [property: JsonPropertyName("accusationsRemaining")] int AccusationsRemaining,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("briefing")] string Briefing,
    [property: JsonPropertyName("publicPlayers")] IReadOnlyList<PublicPlayerDto> PublicPlayers,
    [property: JsonPropertyName("publicClues")] IReadOnlyList<PublicClueDto> PublicClues,
    [property: JsonPropertyName("statements")] IReadOnlyList<PublicStatementDto> Statements,
    [property: JsonPropertyName("questions")] IReadOnlyList<PublicQuestionDto> Questions,
    [property: JsonPropertyName("arrests")] IReadOnlyList<PublicArrestDto> Arrests,
    [property: JsonPropertyName("myPrivateView")] CriminalPrivateViewDto MyPrivateView,
    [property: JsonPropertyName("trial")] TrialDto? Trial = null,
    [property: JsonPropertyName("investigation")] InvestigationDto? Investigation = null,
    [property: JsonPropertyName("incidents")] IReadOnlyList<IncidentDto>? Incidents = null);

/// <summary>Spectator response: public board only, plus the caller's own already-released clues.</summary>
public sealed record SpectatorStateDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("phaseEndsAt")] DateTime? PhaseEndsAt,
    [property: JsonPropertyName("isPaused")] bool IsPaused,
    [property: JsonPropertyName("accusationsRemaining")] int AccusationsRemaining,
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("briefing")] string Briefing,
    [property: JsonPropertyName("publicPlayers")] IReadOnlyList<PublicPlayerDto> PublicPlayers,
    [property: JsonPropertyName("publicClues")] IReadOnlyList<PublicClueDto> PublicClues,
    [property: JsonPropertyName("statements")] IReadOnlyList<PublicStatementDto> Statements,
    [property: JsonPropertyName("questions")] IReadOnlyList<PublicQuestionDto> Questions,
    [property: JsonPropertyName("arrests")] IReadOnlyList<PublicArrestDto> Arrests,
    [property: JsonPropertyName("myPrivateView")] SuspectPrivateViewDto? MyPrivateView,
    [property: JsonPropertyName("trial")] TrialDto? Trial = null,
    [property: JsonPropertyName("investigation")] InvestigationDto? Investigation = null,
    [property: JsonPropertyName("incidents")] IReadOnlyList<IncidentDto>? Incidents = null);

/// <summary>Admin monitoring summary. It excludes private scripts, criminal identity and the solution.</summary>
public sealed record AdminGameStatusDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("roomId")] Guid RoomId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("createdAt")] DateTime CreatedAt,
    [property: JsonPropertyName("playerCount")] int PlayerCount,
    [property: JsonPropertyName("detectiveCount")] int DetectiveCount,
    [property: JsonPropertyName("caseSource")] string? CaseSource,
    [property: JsonPropertyName("caseVariantId")] Guid? CaseVariantId,
    [property: JsonPropertyName("isRunning")] bool IsRunning,
    [property: JsonPropertyName("completedAt")] DateTime? CompletedAt,
    [property: JsonPropertyName("cancellationReason")] string? CancellationReason);

/// <summary>A clue the detectives attached to their accusation.</summary>
public sealed record TrialEvidenceDto(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("body")] string Body);

/// <summary>A line said in the trial: the accused's defense or another player's note.</summary>
public sealed record TrialNoteDto(
    [property: JsonPropertyName("authorUserId")] string AuthorUserId,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("isDefense")] bool IsDefense,
    [property: JsonPropertyName("at")] DateTime At);

/// <summary>
/// The round's trial, public to everyone: the accused, the evidence and reason, what was said,
/// who has voted (never how), and once closed, the count and the verdict.
/// </summary>
public sealed record TrialDto(
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("evidence")] IReadOnlyList<TrialEvidenceDto> Evidence,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("notes")] IReadOnlyList<TrialNoteDto> Notes,
    [property: JsonPropertyName("voterIds")] IReadOnlyList<string> VoterIds,
    [property: JsonPropertyName("votedIds")] IReadOnlyList<string> VotedIds,
    [property: JsonPropertyName("detectiveVotes")] int DetectiveVotes,
    [property: JsonPropertyName("guilty")] bool? Guilty,
    [property: JsonPropertyName("guiltyVotes")] int GuiltyVotes,
    [property: JsonPropertyName("innocentVotes")] int InnocentVotes);

/// <summary>
/// One public line of the investigation log. Anonymous moves (the criminal's doubt and tip)
/// carry no actor.
/// </summary>
public sealed record InvestigationLogDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("actorUserId")] string? ActorUserId,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("targetUserId")] string? TargetUserId,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("at")] DateTime At);

/// <summary>What a move found, shown only to those it belongs to.</summary>
public sealed record InvestigationFindingDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("found")] bool Found,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("at")] DateTime At);

/// <summary>The viewer's character ability.</summary>
public sealed record InvestigationAbilityDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("used")] bool Used);

/// <summary>
/// The investigation layer as the viewer may see it: the public log and disputed clues for all;
/// moves left, choices and findings only for the player who can act on them.
/// </summary>
public sealed record InvestigationDto(
    [property: JsonPropertyName("log")] IReadOnlyList<InvestigationLogDto> Log,
    [property: JsonPropertyName("disputed")] IReadOnlyList<string> Disputed,
    [property: JsonPropertyName("verified")] IReadOnlyList<string> Verified,
    [property: JsonPropertyName("findings")] IReadOnlyList<InvestigationFindingDto> Findings,
    [property: JsonPropertyName("movesLeft")] int? MovesLeft = null,
    [property: JsonPropertyName("movesPerRound")] int? MovesPerRound = null,
    [property: JsonPropertyName("examinable")] IReadOnlyList<string>? Examinable = null,
    [property: JsonPropertyName("times")] IReadOnlyList<string>? Times = null,
    [property: JsonPropertyName("ability")] InvestigationAbilityDto? Ability = null,
    [property: JsonPropertyName("doubtUsed")] bool? DoubtUsed = null,
    [property: JsonPropertyName("tipUsed")] bool? TipUsed = null);

/// <summary>
/// A random event that has fired. An anonymous message's text goes only to its recipient; the
/// rest of the table sees who received one.
/// </summary>
public sealed record IncidentDto(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("recipientUserId")] string? RecipientUserId,
    [property: JsonPropertyName("at")] DateTime At);

/// <summary>The loaded game state handed to the DTO builders.</summary>
public sealed record GameStateData(
    Game Game,
    GameCase? Case,
    string Language,
    IReadOnlyList<UserSummary> Users,
    IReadOnlyList<ClueRecipient> Recipients);

/// <summary>Builds a separate DTO for every audience. No builder shares a "full" model.</summary>
public interface IStateViewBuilder
{
    /// <summary>Public board for a starting game or any caller without a private view.</summary>
    PublicStateDto BuildPublic(GameStateData data, DateTime serverUtc);

    /// <summary>Detective view with detective-only clues.</summary>
    DetectiveViewDto BuildDetective(GameStateData data, GamePlayer viewer, DateTime serverUtc);

    /// <summary>Innocent suspect view with the caller's own script and clues.</summary>
    SuspectViewDto BuildSuspect(GameStateData data, GamePlayer viewer, DateTime serverUtc);

    /// <summary>Criminal view with the caller's own truth and clues.</summary>
    CriminalViewDto BuildCriminal(GameStateData data, GamePlayer viewer, DateTime serverUtc);

    /// <summary>Spectator view: public board only, plus the caller's already-released clues.</summary>
    SpectatorStateDto BuildSpectator(GameStateData data, GamePlayer? viewer, DateTime serverUtc);

    /// <summary>Admin monitoring summary without secrets.</summary>
    AdminGameStatusDto BuildAdmin(GameStateData data, DateTime serverUtc);
}

/// <summary>Resolves the audience and returns one role-scoped DTO.</summary>
public interface IGameStateService
{
    /// <summary>
    /// Returns the caller's authorized view. Non-members receive 404; an admin who is not a
    /// member receives the monitoring view.
    /// </summary>
    Task<object> GetAsync(
        Guid gameId, string userId, bool isAdmin, CancellationToken cancellationToken = default);
}

