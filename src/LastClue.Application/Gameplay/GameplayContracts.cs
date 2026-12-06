using LastClue.Application.Commands;
using LastClue.Application.Domain;
using System.Text.Json.Serialization;

namespace LastClue.Application.Gameplay;

/// <summary>Statement request body. The server derives the author from the authenticated user.</summary>
public sealed record StatementInput(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion);

/// <summary>Question request body. The server assigns the slot; a client-sent slot is ignored.</summary>
public sealed record QuestionInput(
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion);

/// <summary>Answer request body. Only the named target may answer, and only once.</summary>
public sealed record AnswerInput(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion);

/// <summary>Vote request body. The server derives the detective from the authenticated user.</summary>
public sealed record VoteInput(
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion,
    [property: JsonPropertyName("evidenceKeys")] IReadOnlyList<string>? EvidenceKeys = null,
    [property: JsonPropertyName("reason")] string? Reason = null);

/// <summary>A defense (from the accused) or a note (from anyone else) during a trial's discussion.</summary>
public sealed record TrialNoteInput(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion);

/// <summary>One ballot during a trial's vote.</summary>
public sealed record TrialBallotInput(
    [property: JsonPropertyName("guilty")] bool Guilty,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion);

/// <summary>The trial's discussion and vote.</summary>
public interface ITrialService
{
    Task<GameCommandResponse> AddNoteAsync(
        Guid gameId, string userId, Guid idempotencyKey, TrialNoteInput input, CancellationToken cancellationToken = default);

    Task<GameCommandResponse> CastBallotAsync(
        Guid gameId, string userId, Guid idempotencyKey, TrialBallotInput input, CancellationToken cancellationToken = default);
}

/// <summary>
/// One investigation move. <see cref="Kind"/> is examine, link or timeline (detectives), doubt or
/// tip (the criminal), or ability (any suspect, the character's own ability).
/// </summary>
public sealed record InvestigationInput(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("round")] byte Round,
    [property: JsonPropertyName("expectedStateVersion")] long ExpectedStateVersion,
    [property: JsonPropertyName("clueKey")] string? ClueKey = null,
    [property: JsonPropertyName("secondClueKey")] string? SecondClueKey = null,
    [property: JsonPropertyName("time")] string? Time = null,
    [property: JsonPropertyName("targetUserId")] string? TargetUserId = null,
    [property: JsonPropertyName("text")] string? Text = null);

/// <summary>Investigation, deception and character abilities.</summary>
public interface IInvestigationService
{
    Task<GameCommandResponse> ActAsync(
        Guid gameId, string userId, Guid idempotencyKey, InvestigationInput input, CancellationToken cancellationToken = default);
}

/// <summary>Moves an open trial on when its stage deadline passes: discussion to vote, vote to verdict.</summary>
public interface ITrialStepper
{
    /// <summary>Returns null when the game has no open trial, so the phase advances as usual.</summary>
    Task<AccusationResolution?> StepAsync(Game game, DateTime now, long nextVersion, CancellationToken cancellationToken = default);
}

/// <summary>The caller's own vote for the current round, exposed only to that detective.</summary>
public sealed record VoteDto(
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("detectiveUserId")] string DetectiveUserId,
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("submittedAt")] DateTime SubmittedAt);

/// <summary>The public arrest summary. It reveals innocence, never the criminal flag.</summary>
public sealed record VoteArrestDto(
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("targetUserId")] string TargetUserId,
    [property: JsonPropertyName("isInnocentRevealed")] bool IsInnocentRevealed,
    [property: JsonPropertyName("arrestedAt")] DateTime ArrestedAt);

/// <summary>The vote endpoint response: the recorded vote and the arrest it produced, if any.</summary>
public sealed record VoteResponseDto(
    [property: JsonPropertyName("vote")] VoteDto Vote,
    [property: JsonPropertyName("arrest")] VoteArrestDto? Arrest,
    [property: JsonPropertyName("outcome")] string? Outcome,
    [property: JsonPropertyName("stateVersion")] long StateVersion);

/// <summary>Submits one statement per game, round and author.</summary>
public interface IStatementService
{
    Task<GameCommandResponse> SubmitAsync(
        Guid gameId,
        string userId,
        Guid idempotencyKey,
        StatementInput input,
        CancellationToken cancellationToken = default);
}

/// <summary>Asks one of a detective's two questions for a round.</summary>
public interface IQuestionService
{
    Task<GameCommandResponse> AskAsync(
        Guid gameId,
        string userId,
        Guid idempotencyKey,
        QuestionInput input,
        CancellationToken cancellationToken = default);
}

/// <summary>Answers one question addressed to the caller.</summary>
public interface IAnswerService
{
    Task<GameCommandResponse> AnswerAsync(
        Guid gameId,
        string userId,
        Guid questionId,
        Guid idempotencyKey,
        AnswerInput input,
        CancellationToken cancellationToken = default);
}

/// <summary>Records one immutable detective vote and resolves the arrest when the detectives agree.</summary>
public interface IVoteService
{
    Task<GameCommandResponse> VoteAsync(
        Guid gameId,
        string userId,
        Guid idempotencyKey,
        VoteInput input,
        CancellationToken cancellationToken = default);
}

/// <summary>Releases the current round's scheduled clues inside the caller's transaction.</summary>
public interface IClueReleaseService
{
    /// <summary>
    /// Releases every unreleased clue scheduled for the game's current round. Public clues
    /// become visible to the game group; private clues create recipients only for active
    /// eligible players. Returns the number of released clues.
    /// </summary>
    Task<int> ReleaseCurrentRoundAsync(
        Game game,
        long stateVersion,
        DateTime now,
        CancellationToken cancellationToken = default);
}

/// <summary>Scans for expired phases and advances each one at most once.</summary>
public interface IPhaseTimerProcessor
{
    Task<int> ProcessDueAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The result of resolving an accusation round. <see cref="IsTerminal"/> is true when the arrest
/// ended the game; the caller must not advance the round in that case.
/// </summary>
public sealed record AccusationResolution(
    Arrest? Arrest,
    Outcome? Outcome,
    bool IsTerminal,
    GameCommandResponse? Response,
    IReadOnlyList<OutboxMessage> Events)
{
    public static AccusationResolution None { get; } = new(null, null, false, null, []);
}

/// <summary>
/// Resolves the votes of the game's current Accusation round: agreement, the single arrest, its
/// score events and the winner when the arrest ends the game.
/// </summary>
public interface IAccusationResolutionService
{
    Task<AccusationResolution> ResolveAsync(
        Game game,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Outcome hook invoked when the timer leaves an Accusation phase. Task 2 supplies the
/// vote/arrest resolution and winner logic; the round engine only supplies the transition.
/// </summary>
public interface IAccusationOutcomeService
{
    Task<AccusationResolution> ResolveAsync(
        Game game,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);
}

/// <summary>Stable outbox event names used by the round engine and the outcome task.</summary>
public static class GameEvents
{
    public const string PhaseChanged = "PhaseChanged";
    public const string PublicActionAdded = "PublicActionAdded";
    public const string ClueReleased = "ClueReleased";
    public const string GameEnded = "GameEnded";
    public const string GameCompleted = "GameCompleted";
    public const string GameCancelled = "GameCancelled";
    public const string ConnectionStatusChanged = "ConnectionStatusChanged";
}
