using LastClue.Application.Commands;
using LastClue.Application.Domain;
using System.Text.Json.Serialization;

namespace LastClue.Application.Gameplay;

/// <summary>The result of applying finalization inside an open game transaction.</summary>
public sealed record FinalizationChange(
    GameCommandResponse Response,
    IReadOnlyList<OutboxMessage> Events);

/// <summary>The terminal result returned by finalization.</summary>
public sealed record FinalizationResultDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("completedAt")] DateTime CompletedAt,
    [property: JsonPropertyName("stateVersion")] long StateVersion);

/// <summary>
/// Applies the one terminal transaction: outcome, completion, score ledger, achievements and the
/// room's return to the lobby. It is safe to call repeatedly; a completed game returns its stored
/// result and never adds a second set of score entries.
/// </summary>
public interface IFinalizationService
{
    /// <summary>
    /// Applies finalization inside the caller's open transaction. The caller owns the state
    /// version, the outbox events returned here and the final save/commit.
    /// </summary>
    Task<FinalizationChange> ApplyAsync(
        Game game,
        Outcome outcome,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs finalization as its own serialized game command. A repeated or concurrent call with
    /// the same outcome returns the stored result without extra points.
    /// </summary>
    Task<GameCommandResponse> FinalizeAsync(
        Guid gameId,
        Outcome outcome,
        CancellationToken cancellationToken = default);
}
