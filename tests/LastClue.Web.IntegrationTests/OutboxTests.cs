using System.Data.Common;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using LastClue.Web.Realtime;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.SignalR.Client;
namespace LastClue.Web.IntegrationTests;

// ============================================================================
// P1-T4-09 step 3 — outbox delivery guarantees, end to end through the real
// host (dispatcher + watcher enabled, exactly as AccountTestDatabase boots):
//
//   * ordering — a hub-connected member receives LobbyUpdated events in strictly
//     increasing Rooms.StateVersion order, once per eventId, with the payload
//     version equal to the envelope version (P1-T4-07 contract)
//   * no-send-before-commit — an outbox row written inside an open transaction
//     is not delivered until that transaction commits
//   * dispatched rows are marked and never sent again
//
// The dispatcher-only mechanics (crash replay, duplicate safety, private-event
// audience re-checks with a fake hub) are covered by OutboxDispatcherTests;
// this file proves the same guarantees through the real hub and real cookies.
// ============================================================================

public sealed class OutboxTests(AccountTestDatabase database) : IClassFixture<AccountTestDatabase>
{
    private static readonly TimeSpan ExpectTimeout = TimeSpan.FromSeconds(20);

    private TestServer Server => database.Factory.Server;

    [SqlServerFact]
    public async Task Events_are_delivered_in_version_order_and_only_once()
    {
        using var host = await HubTestSession.CreateAsync(Server, "Outbox Host");
        using var member = await HubTestSession.CreateAsync(Server, "Outbox Member");
        using var third = await HubTestSession.CreateAsync(Server, "Outbox Third");

        var room = await host.CreateRoomAsync();
        var memberId = (await member.JoinAsync(room.Code!))
            .Members!.Single(m => m.UserId != room.Host).UserId;

        await using var connection = member.ConnectHub();
        using var events = new LobbyEventCollector(connection);
        await connection.StartAsync();
        await connection.InvokeAsync("JoinRoom", room.RoomId);

        // Every mutation below bumps Rooms.StateVersion exactly once (P1-T4-07).
        await third.JoinAsync(room.Code!);
        await host.ReadyAsync(room.RoomId, true);
        await member.ReadyAsync(room.RoomId, true);
        await member.ReadyAsync(room.RoomId, false);

        await events.WaitForAsync(envelope =>
            envelope.Payload?.Members?.Count == 3
            && envelope.Payload.Members.Any(m => m.UserId == room.Host && m.IsReady),
            ExpectTimeout);
        await events.WaitForQuietAsync(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15));

        var received = events.Snapshot();
        for (var index = 1; index < received.Count; index++)
        {
            Assert.True(received[index].StateVersion > received[index - 1].StateVersion,
                "Events arrived out of version order: "
                + string.Join(", ", received.Select(envelope => envelope.StateVersion)));
        }
        Assert.Equal(received.Count,
            received.Select(envelope => envelope.EventId).Distinct().Count());
        Assert.All(received, envelope => Assert.Equal(envelope.StateVersion, envelope.Payload!.Version));
        Assert.All(received, envelope => Assert.Equal(room.RoomId, envelope.RoomId));

        // The last snapshot reflects the final mutation: host ready, member not.
        var last = received[^1];
        Assert.Equal(3, last.Payload!.Members!.Count);
        Assert.True(last.Payload.Members.Single(m => m.UserId == room.Host).IsReady);
        Assert.False(last.Payload.Members.Single(m => m.UserId == memberId).IsReady);
    }

    [SqlServerFact]
    public async Task Dispatched_events_are_not_sent_again()
    {
        using var host = await HubTestSession.CreateAsync(Server, "Outbox Replay Host");
        using var member = await HubTestSession.CreateAsync(Server, "Outbox Replay Member");
        var room = await host.CreateRoomAsync();
        await member.JoinAsync(room.Code!);

        await using var connection = member.ConnectHub();
        using var events = new LobbyEventCollector(connection);
        await connection.StartAsync();
        await connection.InvokeAsync("JoinRoom", room.RoomId);

        await host.ReadyAsync(room.RoomId, true);
        await host.ReadyAsync(room.RoomId, false);
        await events.WaitForQuietAsync(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15));

        // Drain anything still pending (tails of earlier facts included), then
        // prove an empty batch sends nothing new to the connected member.
        for (var attempt = 0; attempt < 5 && await RunBatchAsync() > 0; attempt++)
        {
        }
        var before = events.Count;
        Assert.Equal(0, await RunBatchAsync());
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(before, events.Count);
    }

    [SqlServerFact]
    public async Task Nothing_is_dispatched_before_its_state_change_commits()
    {
        using var host = await HubTestSession.CreateAsync(Server, "Outbox Tx Host");
        using var member = await HubTestSession.CreateAsync(Server, "Outbox Tx Member");
        var room = await host.CreateRoomAsync();
        await member.JoinAsync(room.Code!);

        await using var connection = member.ConnectHub();
        using var events = new LobbyEventCollector(connection);
        await connection.StartAsync();
        await connection.InvokeAsync("JoinRoom", room.RoomId);

        // An in-flight LobbyUpdated write, exactly like RoomService performs one
        // inside its transaction: row added through the scoped writer, saved,
        // NOT yet committed.
        Guid inFlightId;
        await using (var writerScope = database.Factory.Services.CreateAsyncScope())
        {
            var context = writerScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var transaction = await context.Database.BeginTransactionAsync();
            var inFlight = writerScope.ServiceProvider.GetRequiredService<IOutboxWriter>()
                .AddRoom(room.RoomId, 424_242L, "LobbyUpdated", "{}");
            await context.SaveChangesAsync();
            inFlightId = inFlight.Id;

            // A dispatch cycle while the row is uncommitted must not deliver it.
            // Under locking read-committed the dispatcher's pending read blocks
            // on the uncommitted row (OutboxDispatcherTests documents the same
            // behavior), so the cycle either times out or returns - in both
            // cases nothing is sent.
            await using var dispatchScope = database.Factory.Services.CreateAsyncScope();
            var dispatchContext = dispatchScope.ServiceProvider.GetRequiredService<AppDbContext>();
            dispatchContext.Database.SetCommandTimeout(5);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                await dispatchScope.ServiceProvider.GetRequiredService<OutboxBatchProcessor>()
                    .DispatchPendingBatchAsync(cancellation.Token);
            }
            catch (Exception failure) when (failure is DbException or OperationCanceledException)
            {
                // The pending read was blocked on the uncommitted row: no send.
            }

            var alreadySent = events.Snapshot();
            Assert.True(alreadySent.All(envelope => !Matches(envelope.EventId, inFlightId)),
                "The uncommitted event was delivered before its transaction committed.");

            await transaction.CommitAsync();
        }

        // After the commit the row is deliverable; force a batch so the
        // background loop's backoff cannot delay the proof.
        await RunBatchAsync();
        var delivered = await events.WaitForAsync(
            envelope => Matches(envelope.EventId, inFlightId), ExpectTimeout);
        Assert.Equal(424_242L, delivered.StateVersion);

        await using var verifyScope = database.Factory.Services.CreateAsyncScope();
        var stored = await verifyScope.ServiceProvider.GetRequiredService<AppDbContext>()
            .OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == inFlightId);
        Assert.NotNull(stored.DispatchedAt);
    }

    // ========================================================================
    // Helpers
    // ========================================================================

    private async Task<int> RunBatchAsync()
    {
        await using var scope = database.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxBatchProcessor>()
            .DispatchPendingBatchAsync();
    }

    private static bool Matches(string? eventId, Guid id) =>
        string.Equals(eventId, id.ToString(), StringComparison.OrdinalIgnoreCase);
}
