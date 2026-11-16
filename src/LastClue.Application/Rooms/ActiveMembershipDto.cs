using LastClue.Application.Domain;

namespace LastClue.Application.Rooms;

/// <summary>
/// P1-T4-08 — the signed-in player's unfinished membership, used by the Home page to
/// render the Resume button (server-side only; there is deliberately no public
/// endpoint for this — the Home controller asks <c>IRoomService</c> directly).
/// Null when the player belongs to no open room.
/// </summary>
/// <param name="RoomId">The room the player still belongs to.</param>
/// <param name="Code">The room's human-readable join code (display only).</param>
/// <param name="Status">
/// Current <see cref="RoomStatus"/>. <c>Lobby</c>/<c>Starting</c> memberships resume to
/// the lobby page; <c>Active</c> memberships resume to the game screen once it exists.
/// </param>
/// <param name="GameId">The room's game once one has been created; null before that.</param>
public sealed record ActiveMembershipDto(
    Guid RoomId,
    string Code,
    RoomStatus Status,
    Guid? GameId);
