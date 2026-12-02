using System.Data.Common;
using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Application.Security;
using LastClue.Infrastructure.Outbox;
using LastClue.Infrastructure.Persistence;
using LastClue.Web.Configuration;
using LastClue.Web.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LastClue.Web.IntegrationTests;

public sealed class OutboxDispatcherTests(OutboxTestDatabase fixture) : IClassFixture<OutboxTestDatabase>
{
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [SqlServerFact]
    public async Task The_writer_is_registered_and_shares_the_callers_scope()
    {
        await using var scope = fixture.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();
        Assert.IsType<OutboxWriter>(writer);

        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var message = writer.AddRoom(Guid.NewGuid(), 1, "LobbyUpdated", "{}");
        Assert.Contains(database.ChangeTracker.Entries<OutboxMessage>(),
            entry => entry.Entity == message);
    }

    [SqlServerFact]
    public async Task Nothing_is_dispatched_while_the_writing_transaction_is_still_open()
    {
        Guid roomId;
        await using (var writerScope = fixture.CreateScope())
        {
            var database = writerScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var room = NewRoom();
            database.Rooms.Add(room);
            var unit = writerScope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await unit.BeginTransactionAsync();
            new OutboxWriter(database, TimeProvider.System)
                .AddRoom(room.Id, room.StateVersion, "LobbyUpdated", "{}");
            await database.SaveChangesAsync();
            roomId = room.Id;

            // The dispatcher reads through its own connection. Under locking
            // read-committed it blocks on the uncommitted row until it is cancelled;
            // under snapshot isolation it simply sees nothing. Either way: no send.
            await using var readerScope = fixture.CreateScope();
            var reader = readerScope.ServiceProvider.GetRequiredService<AppDbContext>();
            reader.Database.SetCommandTimeout(5);
            var fake = new FakeHubContext();
            var processor = CreateProcessor(readerScope, fake);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                Assert.Equal(0, await processor.DispatchPendingBatchAsync(cancellation.Token));
            }
            catch (Exception failure) when (failure is DbException or OperationCanceledException or InvalidOperationException)
            {
                // The read was blocked on the uncommitted row. When the cancellation lands while
                // SqlClient is reading, it can surface as "The connection is closed" instead.
            }
            Assert.Empty(fake.Sent);

            await unit.CommitAsync();
        }

        await using var dispatchScope = fixture.CreateScope();
        var after = new FakeHubContext();
        var second = CreateProcessor(dispatchScope, after);
        Assert.Equal(1, await second.DispatchPendingBatchAsync());

        var sent = Assert.Single(after.Sent);
        Assert.Equal("group:" + GameHub.RoomGroup(roomId), sent.Group);
        Assert.Equal("LobbyUpdated", sent.Method);
    }

    [SqlServerFact]
    public async Task A_failure_before_the_send_completes_leaves_the_message_for_a_later_retry()
    {
        var roomId = await CommitRoomMessageAsync();

        var failing = new FakeHubContext();
        failing.Failures.Enqueue(new InvalidOperationException("The hub connection failed."));
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, failing);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => processor.DispatchPendingBatchAsync());
        }

        await using (var check = fixture.CreateScope())
        {
            var database = check.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await database.OutboxMessages.AsNoTracking()
                .SingleAsync(message => message.RoomId == roomId);
            Assert.Null(stored.DispatchedAt);
        }

        // Restart: the unsent message replays and is delivered exactly once.
        var recovered = new FakeHubContext();
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, recovered);
            Assert.Equal(1, await processor.DispatchPendingBatchAsync());
        }
        Assert.Single(recovered.Sent);

        await using (var check = fixture.CreateScope())
        {
            var database = check.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await database.OutboxMessages.AsNoTracking()
                .Where(message => message.RoomId == roomId)
                .AllAsync(message => message.DispatchedAt != null));
        }
    }

    [SqlServerFact]
    public async Task A_crash_after_the_send_replays_the_event_with_the_same_event_id()
    {
        var roomId = await CommitRoomMessageAsync();

        var first = new FakeHubContext();
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, first);
            Assert.Equal(1, await processor.DispatchPendingBatchAsync());
        }

        // Simulate a crash between the send and the DispatchedAt update.
        await using (var scope = fixture.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await database.OutboxMessages.SingleAsync(message => message.RoomId == roomId);
            stored.DispatchedAt = null;
            await database.SaveChangesAsync();
        }

        var second = new FakeHubContext();
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, second);
            Assert.Equal(1, await processor.DispatchPendingBatchAsync());
        }

        // The duplicate is harmless for clients because both carry the same eventId.
        var firstEnvelope = EnvelopeOf(Assert.Single(first.Sent));
        var secondEnvelope = EnvelopeOf(Assert.Single(second.Sent));
        Assert.Equal(firstEnvelope.EventId, secondEnvelope.EventId);
        Assert.Equal(firstEnvelope.StateVersion, secondEnvelope.StateVersion);
    }

    [SqlServerFact]
    public async Task Private_events_are_re_checked_at_send_time_and_only_current_members_receive_them()
    {
        var game = await SeedActiveGameAsync();

        await using (var scope = fixture.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var writer = new OutboxWriter(database, TimeProvider.System);
            writer.AddPrivate(game.GameId, game.ActiveUserId, 5, "ClueReleased", "{\"clueKey\":\"motive\"}");
            writer.AddPrivate(game.GameId, game.DepartedUserId, 5, "ClueReleased", "{}");
            writer.AddPrivate(game.GameId, game.ArrestedUserId, 5, "ClueReleased", "{}");
            writer.AddPrivate(game.GameId, game.InactiveUserId, 5, "ClueReleased", "{}");
            writer.AddGame(game.GameId, 5, "StateChanged", "{}");
            await database.SaveChangesAsync();
        }

        var fake = new FakeHubContext();
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, fake);
            // Skipped rows are also marked, so all five leave the queue.
            Assert.Equal(5, await processor.DispatchPendingBatchAsync());
        }

        Assert.Equal(2, fake.Sent.Count);
        var privateEvent = Assert.Single(fake.Sent, sent =>
            sent.Group == "group:" + GameHub.PrivateGroup(game.GameId, game.ActiveUserId));
        Assert.Equal("ClueReleased", privateEvent.Method);
        var envelope = EnvelopeOf(privateEvent);
        Assert.Equal("motive", envelope.Payload.GetProperty("clueKey").GetString());
        Assert.Single(fake.Sent, sent => sent.Group == "group:" + GameHub.GameGroup(game.GameId));

        await using (var verify = fixture.CreateScope())
        {
            var database = verify.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await database.OutboxMessages.AsNoTracking()
                .Where(message => message.GameId == game.GameId)
                .AllAsync(message => message.DispatchedAt != null));
        }
    }

    [SqlServerFact]
    public async Task Messages_are_delivered_in_version_order_with_a_stable_tiebreak()
    {
        var roomId = await CommitRoomAsync();
        await using (var scope = fixture.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            database.OutboxMessages.AddRange(
                RoomRow(roomId, 3, Now),
                RoomRow(roomId, 1, Now),
                RoomRow(roomId, 2, Now));
            await database.SaveChangesAsync();
        }

        var fake = new FakeHubContext();
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, fake);
            Assert.Equal(3, await processor.DispatchPendingBatchAsync());
        }

        Assert.Equal(new long[] { 1, 2, 3 },
            fake.Sent.Select(sent => EnvelopeOf(sent).StateVersion).ToArray());
    }

    [SqlServerFact]
    public async Task Room_scoped_private_rows_are_marked_without_ever_being_broadcast()
    {
        var roomId = await CommitRoomAsync();
        await using (var scope = fixture.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            database.OutboxMessages.Add(new OutboxMessage
            {
                RoomId = roomId,
                UserId = "host-user",
                StateVersion = 2,
                Audience = OutboxAudience.Private,
                EventType = "HostOnlyEvent",
                PayloadJson = "{\"secret\":\"never-broadcast\"}",
                CreatedAt = Now
            });
            await database.SaveChangesAsync();
        }

        var fake = new FakeHubContext();
        await using (var scope = fixture.CreateScope())
        {
            var processor = CreateProcessor(scope, fake);
            Assert.Equal(1, await processor.DispatchPendingBatchAsync());
        }

        Assert.Empty(fake.Sent);
        await using (var verify = fixture.CreateScope())
        {
            var database = verify.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await database.OutboxMessages.AsNoTracking()
                .Where(message => message.RoomId == roomId)
                .AllAsync(message => message.DispatchedAt != null));
        }
    }

    private static OutboxBatchProcessor CreateProcessor(AsyncServiceScope scope, FakeHubContext hub) => new(
        scope.ServiceProvider.GetRequiredService<AppDbContext>(),
        scope.ServiceProvider.GetRequiredService<IGameAuthorization>(),
        hub,
        new OutboxEventFactory(TimeProvider.System),
        TimeProvider.System,
        NullLogger<OutboxBatchProcessor>.Instance,
        Options.Create(new OutboxDispatcherOptions()));

    private static OutboxEventEnvelope EnvelopeOf(SentEvent sent) =>
        Assert.IsType<OutboxEventEnvelope>(sent.Arguments.Single());

    private static Room NewRoom() => new()
    {
        Id = Guid.NewGuid(),
        Code = Guid.NewGuid().ToString("N")[..10],
        Language = "en",
        StateVersion = 2,
        CreatedAt = Now
    };

    private static OutboxMessage RoomRow(Guid roomId, long stateVersion, DateTime createdAt) => new()
    {
        RoomId = roomId,
        StateVersion = stateVersion,
        Audience = OutboxAudience.Public,
        EventType = "LobbyUpdated",
        PayloadJson = "{}",
        CreatedAt = createdAt
    };

    private async Task<Guid> CommitRoomAsync()
    {
        await using var scope = fixture.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var room = NewRoom();
        database.Rooms.Add(room);
        await database.SaveChangesAsync();
        return room.Id;
    }

    private async Task<Guid> CommitRoomMessageAsync()
    {
        await using var scope = fixture.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var room = NewRoom();
        database.Rooms.Add(room);
        new OutboxWriter(database, TimeProvider.System)
            .AddRoom(room.Id, room.StateVersion, "LobbyUpdated", "{}");
        await database.SaveChangesAsync();
        return room.Id;
    }

    private sealed record SeededGame(
        Guid GameId, string ActiveUserId, string DepartedUserId, string ArrestedUserId, string InactiveUserId);

    private async Task<SeededGame> SeedActiveGameAsync()
    {
        await using var scope = fixture.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var active = new AppUser { DisplayName = "Outbox active", CreatedAt = Now };
        var departed = new AppUser { DisplayName = "Outbox departed", CreatedAt = Now };
        var arrested = new AppUser { DisplayName = "Outbox arrested", CreatedAt = Now };
        var inactive = new AppUser { DisplayName = "Outbox inactive", CreatedAt = Now };
        var settings = new SettingsVersion
        {
            Id = Guid.NewGuid(),
            VersionNo = (await database.SettingsVersions.MaxAsync(version => (int?)version.VersionNo) ?? 0) + 1,
            ValuesJson = "{}",
            PublishedAt = Now,
            ChangedBy = active.Id
        };
        var room = NewRoom();
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.Id,
            Number = 1,
            SettingsVersionId = settings.Id,
            Status = GameStatus.Active,
            Phase = Phase.Statements,
            Round = 1,
            StateVersion = 4,
            SettingsJson = "{}",
            CreatedAt = Now
        };
        game.Players.Add(new GamePlayer { UserId = active.Id, Role = GameRole.Detective, IsActive = true });
        game.Players.Add(new GamePlayer { UserId = departed.Id, Role = GameRole.Innocent, IsActive = true, DepartedAt = Now });
        game.Players.Add(new GamePlayer { UserId = arrested.Id, Role = GameRole.Innocent, IsActive = true, IsArrested = true });
        game.Players.Add(new GamePlayer { UserId = inactive.Id, Role = GameRole.Innocent, IsActive = false });

        database.Users.AddRange(active, departed, arrested, inactive);
        database.SettingsVersions.Add(settings);
        database.Rooms.Add(room);
        database.Games.Add(game);
        await database.SaveChangesAsync();

        return new SeededGame(game.Id, active.Id, departed.Id, arrested.Id, inactive.Id);
    }
}
