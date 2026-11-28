using System.Text.Json;
using LastClue.Application.Domain;

namespace LastClue.Web.Realtime;

/// <summary>Builds the client-facing event envelope for a stored outbox message.</summary>
public sealed class OutboxEventFactory(TimeProvider clock)
{
    public OutboxEventEnvelope Create(OutboxMessage message) => new(
        message.Id.ToString(),
        message.RoomId,
        message.GameId,
        message.StateVersion,
        message.EventType,
        clock.GetUtcNow().UtcDateTime,
        ParsePayload(message.PayloadJson));

    private static JsonElement ParsePayload(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Producers are reviewed code paths and the case tables enforce ISJSON, but a
            // malformed row must never stop the dispatcher: deliver the raw text instead.
            return JsonSerializer.SerializeToElement(json);
        }
    }
}
