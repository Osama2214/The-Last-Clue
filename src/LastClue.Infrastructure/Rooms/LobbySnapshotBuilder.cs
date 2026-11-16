using System.Text.Json;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Rooms;

/// <summary>
/// Builds the LobbyUpdated payload (a full lobby snapshot) from the caller's
/// <see cref="AppDbContext"/> plus the in-memory presence tracker.
///
/// When resolved in the same scope as RoomService (both scoped), the member query runs
/// on the same context, so a snapshot built inside RoomService's open transaction
/// already includes that transaction's uncommitted member changes.
/// </summary>
public sealed class LobbySnapshotBuilder(AppDbContext database, LobbyPresence presence)
{
    /// <summary>
    /// Builds the snapshot. Members are listed in join order (JoinedAt, then UserId as a
    /// stable tiebreak); only active memberships (LeftAt IS NULL) are included.
    /// </summary>
    public async Task<LobbyUpdatedDto> BuildAsync(
        Guid roomId, string? hostUserId, long stateVersion, CancellationToken cancellationToken = default)
    {
        var members = await (
            from member in database.RoomMembers
            where member.RoomId == roomId && member.LeftAt == null
            join user in database.Users on member.UserId equals user.Id
            orderby member.JoinedAt, member.UserId
            select new
            {
                member.UserId,
                user.DisplayName,
                user.AvatarSeed,
                member.IsReady
            }
        ).ToListAsync(cancellationToken);

        return new LobbyUpdatedDto(
            roomId,
            hostUserId,
            members.Select(member => new LobbyMemberDto(
                member.UserId,
                member.DisplayName,
                member.AvatarSeed,
                member.IsReady,
                presence.IsConnected(roomId, member.UserId)))
                .ToList(),
            stateVersion);
    }

    /// <summary>Builds the snapshot and serializes it to the payload JSON for the outbox row.</summary>
    public async Task<string> BuildPayloadAsync(
        Guid roomId, string? hostUserId, long stateVersion, CancellationToken cancellationToken = default) =>
        JsonSerializer.Serialize(
            await BuildAsync(roomId, hostUserId, stateVersion, cancellationToken));
}
