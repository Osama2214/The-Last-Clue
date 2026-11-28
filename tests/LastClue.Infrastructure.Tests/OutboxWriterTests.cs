using LastClue.Application.Domain;
using LastClue.Infrastructure.Outbox;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Tests;

public sealed class OutboxWriterTests
{
    private static AppDbContext CreateDatabase() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer()
        .Options);

    [Fact]
    public void Room_events_carry_the_public_audience_and_join_the_callers_context()
    {
        using var database = CreateDatabase();
        var writer = new OutboxWriter(database, TimeProvider.System);

        var message = writer.AddRoom(Guid.NewGuid(), 4, "LobbyUpdated", "{}");

        Assert.Null(message.GameId);
        Assert.Null(message.UserId);
        Assert.Equal(OutboxAudience.Public, message.Audience);
        Assert.Equal("LobbyUpdated", message.EventType);
        Assert.Equal(4L, message.StateVersion);
        // The row is tracked by the caller's context, so it commits with the state change.
        Assert.Contains(database.ChangeTracker.Entries<OutboxMessage>(),
            entry => entry.Entity == message);
    }

    [Fact]
    public void Game_events_can_be_public_or_private_to_one_member()
    {
        using var database = CreateDatabase();
        var writer = new OutboxWriter(database, TimeProvider.System);
        var gameId = Guid.NewGuid();

        var publicEvent = writer.AddGame(gameId, 7, "StateChanged", "{}");
        var privateEvent = writer.AddPrivate(gameId, "user-1", 7, "ClueReleased", "{}");

        Assert.Null(publicEvent.RoomId);
        Assert.Null(publicEvent.UserId);
        Assert.Equal(OutboxAudience.Public, publicEvent.Audience);

        Assert.Null(privateEvent.RoomId);
        Assert.Equal("user-1", privateEvent.UserId);
        Assert.Equal(OutboxAudience.Private, privateEvent.Audience);

        Assert.Equal(2, database.ChangeTracker.Entries<OutboxMessage>().Count());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Blank_event_types_are_rejected(string eventType)
    {
        using var database = CreateDatabase();
        var writer = new OutboxWriter(database, TimeProvider.System);

        Assert.Throws<ArgumentException>(() => writer.AddRoom(Guid.NewGuid(), 1, eventType, "{}"));
        Assert.Throws<ArgumentException>(() => writer.AddGame(Guid.NewGuid(), 1, eventType, "{}"));
        Assert.Throws<ArgumentException>(() =>
            writer.AddPrivate(Guid.NewGuid(), "user-1", 1, eventType, "{}"));
    }

    [Fact]
    public void Blank_payloads_and_missing_recipients_are_rejected()
    {
        using var database = CreateDatabase();
        var writer = new OutboxWriter(database, TimeProvider.System);

        Assert.Throws<ArgumentException>(() => writer.AddRoom(Guid.NewGuid(), 1, "LobbyUpdated", " "));
        Assert.Throws<ArgumentException>(() =>
            writer.AddPrivate(Guid.NewGuid(), " ", 1, "ClueReleased", "{}"));
    }

    [Fact]
    public void CreatedAt_comes_from_the_injected_clock()
    {
        using var database = CreateDatabase();
        var fixedMoment = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var writer = new OutboxWriter(database, new FixedClock(fixedMoment));

        var message = writer.AddRoom(Guid.NewGuid(), 1, "LobbyUpdated", "{}");

        Assert.Equal(fixedMoment.UtcDateTime, message.CreatedAt);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
