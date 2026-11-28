using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;

namespace LastClue.Infrastructure.Outbox;

/// <summary>
/// Adds outbox messages to the scoped <see cref="AppDbContext"/> the caller is already
/// using. Because the message joins the same change tracker and the same unit of work,
/// it commits (or rolls back) with the state change it describes - the dispatcher only
/// ever sees committed rows.
/// </summary>
public sealed class OutboxWriter(AppDbContext database, TimeProvider clock) : IOutboxWriter
{
    public OutboxMessage AddRoom(Guid roomId, long stateVersion, string eventType, string payloadJson)
    {
        Validate(eventType, payloadJson);
        var message = NewMessage(eventType, payloadJson, stateVersion, OutboxAudience.Public);
        message.RoomId = roomId;
        database.OutboxMessages.Add(message);
        return message;
    }

    public OutboxMessage AddGame(Guid gameId, long stateVersion, string eventType, string payloadJson)
    {
        Validate(eventType, payloadJson);
        var message = NewMessage(eventType, payloadJson, stateVersion, OutboxAudience.Public);
        message.GameId = gameId;
        database.OutboxMessages.Add(message);
        return message;
    }

    public OutboxMessage AddPrivate(Guid gameId, string userId, long stateVersion, string eventType, string payloadJson)
    {
        Validate(eventType, payloadJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var message = NewMessage(eventType, payloadJson, stateVersion, OutboxAudience.Private);
        message.GameId = gameId;
        message.UserId = userId;
        database.OutboxMessages.Add(message);
        return message;
    }

    private OutboxMessage NewMessage(string eventType, string payloadJson, long stateVersion, string audience) => new()
    {
        Audience = audience,
        EventType = eventType,
        PayloadJson = payloadJson,
        StateVersion = stateVersion,
        CreatedAt = clock.GetUtcNow().UtcDateTime
    };

    private static void Validate(string eventType, string payloadJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);
    }
}
