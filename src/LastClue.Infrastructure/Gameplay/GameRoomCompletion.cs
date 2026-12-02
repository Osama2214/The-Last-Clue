using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Persistence;
using LastClue.Infrastructure.Rooms;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Returns a game's room to the lobby after a terminal outcome. Readiness is cleared for every
/// active member, the room version is incremented once and a full <c>LobbyUpdated</c> snapshot is
/// queued so lobby clients converge without a manual refresh.
/// </summary>
internal sealed class GameRoomCompletion(
    AppDbContext database,
    LobbySnapshotBuilder snapshotBuilder,
    IOutboxWriter outbox)
{
    public async Task ReturnToLobbyAsync(Guid roomId, CancellationToken cancellationToken = default)
    {
        if (database.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Start a transaction before returning a room to the lobby.");

        var room = await database.Rooms
            .FromSql($"SELECT * FROM [dbo].[Rooms] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {roomId}")
            .Include(candidate => candidate.Members)
            .SingleOrDefaultAsync(cancellationToken);
        if (room is null)
            return;

        // A closed room is never reopened; a room already back in the lobby needs no second event.
        if (room.Status is not (RoomStatus.Active or RoomStatus.Starting))
            return;

        room.Status = RoomStatus.Lobby;
        foreach (var member in room.Members.Where(member => member.LeftAt is null))
            member.IsReady = false;

        room.StateVersion++;
        var payload = await snapshotBuilder.BuildPayloadAsync(
            room.Id, room.HostUserId, room.StateVersion, cancellationToken);
        outbox.AddRoom(room.Id, room.StateVersion, LobbyEvents.LobbyUpdated, payload);
    }
}
