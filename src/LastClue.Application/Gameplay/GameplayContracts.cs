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
/// Outcome hook invoked when the timer leaves an Accusation phase. Phase 2 Task 2
/// implements the vote/arrest resolution; the round engine only supplies the transition.
/// </summary>
public interface IAccusationOutcomeService
{
    Task ResolveAsync(
        Game game,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);
}

/// <summary>Stable outbox event names used by the round engine.</summary>
public static class GameEvents
{
    public const string PhaseChanged = "PhaseChanged";
    public const string PublicActionAdded = "PublicActionAdded";
    public const string ClueReleased = "ClueReleased";
    public const string GameEnded = "GameEnded";
}
