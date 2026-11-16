using System.Text.Json.Serialization;

namespace LastClue.Application.Rooms;

/// <summary>
/// The payload of every LobbyUpdated event: a full snapshot of the lobby, so clients
/// can render directly from the event (or fall back to reloading). Every LobbyUpdated
/// event corresponds to exactly one Rooms.StateVersion increment, so versions are
/// strictly increasing per room and clients can safely drop older versions.
/// </summary>
public sealed record LobbyUpdatedDto(
    [property: JsonPropertyName("roomId")] Guid RoomId,
    [property: JsonPropertyName("hostUserId")] string? HostUserId,
    [property: JsonPropertyName("members")] IReadOnlyList<LobbyMemberDto> Members,
    [property: JsonPropertyName("version")] long Version);

/// <summary>One row of the members array. Nullable name/avatarSeed fall back to initials on the client.</summary>
public sealed record LobbyMemberDto(
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("avatarSeed")] string? AvatarSeed,
    [property: JsonPropertyName("isReady")] bool IsReady,
    [property: JsonPropertyName("isConnected")] bool IsConnected);
