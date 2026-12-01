using System.Text.Json.Serialization;

namespace LastClue.Application.Gameplay;

/// <summary>The presence state published for one game member.</summary>
public enum ConnectionStatus
{
    /// <summary>The member has at least one live connection.</summary>
    Connected,

    /// <summary>The member lost their last connection but is inside the reconnect window.</summary>
    Reconnecting,

    /// <summary>The member departed and no longer participates in the game.</summary>
    Inactive
}

/// <summary>
/// Safe reason values for <see cref="ConnectionStatusChangedDto"/>. They describe the cause
/// without naming a role, a character or any case content.
/// </summary>
public static class ConnectionStatusReasons
{
    public const string Connected = "connected";
    public const string Reconnected = "reconnected";
    public const string LastConnectionLost = "last-connection-lost";
    public const string RepeatLoss = "repeat-loss";
    public const string DeliberateLeave = "deliberate-leave";
    public const string GraceExpired = "grace-expired";
    public const string Recovery = "recovery";
}

/// <summary>
/// Public payload of the <c>ConnectionStatusChanged</c> event. It carries presence and shared
/// pause information only; no role, script or solution is ever included.
/// </summary>
public sealed record ConnectionStatusChangedDto(
    [property: JsonPropertyName("gameId")] Guid GameId,
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("graceUntil")] DateTime? GraceUntil,
    [property: JsonPropertyName("isPaused")] bool IsPaused,
    [property: JsonPropertyName("pauseStartedAt")] DateTime? PauseStartedAt,
    [property: JsonPropertyName("phaseEndsAt")] DateTime? PhaseEndsAt,
    [property: JsonPropertyName("stateVersion")] long StateVersion);
