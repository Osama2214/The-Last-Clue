using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LastClue.Infrastructure.Rooms;

/// <summary>
/// Publishes LobbyUpdated events for presence flips (P1-T4-07). The room version is
/// bumped optimistically - the Rooms concurrency token (proven by the stale-room
/// repository test) rejects racing writers, which are retried after reloading. This
/// serializes cleanly against RoomService's UPDLOCK lobby mutations: whichever writer
/// commits first wins the version, the other retries.
/// </summary>
public sealed class LobbyEventPublisher(
    AppDbContext database,
    IOutboxWriter outbox,
    LobbySnapshotBuilder builder,
    ILogger<LobbyEventPublisher> logger) : ILobbyEventPublisher
{
    private const int MaxAttempts = 4;

    public async Task PublishPresenceChangedAsync(
        Guid roomId, string userId, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var room = await database.Rooms
                    .SingleOrDefaultAsync(room => room.Id == roomId, cancellationToken);
                if (room is null || room.Status != RoomStatus.Lobby)
                    return; // the lobby is not live: nothing observable to announce

                var isStillMember = await database.RoomMembers.AnyAsync(member =>
                    member.RoomId == roomId && member.UserId == userId && member.LeftAt == null,
                    cancellationToken);
                if (!isStillMember)
                    return; // the flip happened after the member left: no payload change

                room.StateVersion++;
                var payload = await builder.BuildPayloadAsync(
                    room.Id, room.HostUserId, room.StateVersion, cancellationToken);
                outbox.AddRoom(room.Id, room.StateVersion, LobbyEvents.LobbyUpdated, payload);
                await database.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                // Another lobby write (a RoomService mutation or a concurrent presence
                // event) committed first; reload and publish with the next version.
                logger.LogDebug(
                    "Retrying the lobby presence event for room {RoomId} (attempt {Attempt}).",
                    roomId, attempt + 1);
                database.ChangeTracker.Clear();
            }
        }
    }
}
