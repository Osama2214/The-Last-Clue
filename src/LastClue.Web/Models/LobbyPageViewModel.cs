namespace LastClue.Web.Models;

/// <summary>
/// P1-T4-08 — lobby page shell model. The full room state (code, members, readiness,
/// presence, host and version) is fetched client-side from
/// <c>GET /api/v1/rooms/{roomId}</c> and kept current through <c>LobbyUpdated</c> events.
/// </summary>
/// <param name="RoomId">Room whose lobby is displayed (from the route).</param>
/// <param name="CurrentUserId">The signed-in player's user id (string; matches member ids in the API and events).</param>
public sealed record LobbyPageViewModel(Guid RoomId, string CurrentUserId);
