using System.Text.Json.Serialization;

namespace LastClue.Application.GameState;

/// <summary>One finalized score row of a player.</summary>
public sealed record ScoreEntryDto(
    [property: JsonPropertyName("eventKey")] string EventKey,
    [property: JsonPropertyName("delta")] int Delta);

/// <summary>One player's outcome and score breakdown.</summary>
public sealed record PlayerScoreDto(
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("avatarSeed")] string? AvatarSeed,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("characterKey")] string? CharacterKey,
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("entries")] IReadOnlyList<ScoreEntryDto> Entries,
    [property: JsonPropertyName("characterName")] string? CharacterName = null,
    [property: JsonPropertyName("characterRole")] string? CharacterRole = null);

/// <summary>One line of the case's hidden timeline, shown once the case is closed.</summary>
public sealed record TimelineEntryDto(
    [property: JsonPropertyName("time")] string Time,
    [property: JsonPropertyName("event")] string Event);

/// <summary>A clue that was released during the game, in the order it came out.</summary>
public sealed record RevealedClueDto(
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("audience")] string Audience,
    [property: JsonPropertyName("body")] string Body);

/// <summary>What one player did during the game, for the closing awards.</summary>
public sealed record PlayerStatsDto(
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("words")] int Words,
    [property: JsonPropertyName("statements")] int Statements,
    [property: JsonPropertyName("questionsAsked")] int QuestionsAsked,
    [property: JsonPropertyName("questionsReceived")] int QuestionsReceived,
    [property: JsonPropertyName("unanswered")] int Unanswered,
    [property: JsonPropertyName("votedCriminalRound")] int? VotedCriminalRound,
    [property: JsonPropertyName("wasArrested")] bool WasArrested);

/// <summary>
/// The terminal result of a completed game. The solution is included here and nowhere else; it is
/// returned only to members of the completed game.
/// </summary>
public sealed record CompletedResultDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("roomId")] Guid RoomId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("solution")] string Solution,
    [property: JsonPropertyName("completedAt")] DateTime CompletedAt,
    [property: JsonPropertyName("round")] int Round,
    [property: JsonPropertyName("myUserId")] string MyUserId,
    [property: JsonPropertyName("myTotal")] int MyTotal,
    [property: JsonPropertyName("players")] IReadOnlyList<PlayerScoreDto> Players,
    [property: JsonPropertyName("timeline")] IReadOnlyList<TimelineEntryDto>? Timeline = null,
    [property: JsonPropertyName("clues")] IReadOnlyList<RevealedClueDto>? Clues = null,
    [property: JsonPropertyName("stats")] IReadOnlyList<PlayerStatsDto>? Stats = null);

/// <summary>
/// The result of a cancelled game: the safe reason and a zero score effect. It never carries the
/// solution.
/// </summary>
public sealed record CancelledResultDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("roomId")] Guid RoomId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("cancellationReason")] string CancellationReason,
    [property: JsonPropertyName("completedAt")] DateTime? CompletedAt,
    [property: JsonPropertyName("scoreEffect")] int ScoreEffect,
    [property: JsonPropertyName("players")] IReadOnlyList<PlayerScoreDto> Players);

/// <summary>
/// Serves the terminal result to game members. An active or starting game is not available yet; a
/// cancelled game never exposes the solution; a non-member receives 404.
/// </summary>
public interface IResultService
{
    Task<object> GetAsync(
        Guid gameId,
        string userId,
        CancellationToken cancellationToken = default);
}
