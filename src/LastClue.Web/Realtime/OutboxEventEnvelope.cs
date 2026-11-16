using System.Text.Json.Serialization;

namespace LastClue.Web.Realtime;

/// <summary>
/// The wire contract delivered to SignalR clients. The event is sent as a single
/// argument to a hub method named after the event type, for example:
/// <c>hub.on("StateChanged", envelope =&gt; ...)</c>.
/// Property names are pinned with <see cref="JsonPropertyNameAttribute"/> so the
/// contract does not depend on hub protocol serializer defaults.
/// </summary>
/// <param name="EventId">
/// Stable identifier of the outbox row. Delivery is at-least-once, so clients MUST
/// deduplicate by this id.
/// </param>
/// <param name="StateVersion">
/// Rooms.StateVersion for room events, Games.StateVersion for game events; used by
/// clients to apply events in order and drop stale reloads.
/// </param>
public sealed record OutboxEventEnvelope(
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("roomId")] Guid? RoomId,
    [property: JsonPropertyName("gameId")] Guid? GameId,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("payload")] System.Text.Json.JsonElement Payload);
