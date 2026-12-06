using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Fires the game's random event when its round and phase open, inside the phase timer's
/// transaction. A surprise clue lands on the table as a released public clue; the other kinds
/// are records the state view reads.
/// </summary>
internal sealed class IncidentService(AppDbContext database)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<OutboxMessage>> FireDueAsync(
        Game game, DateTime now, long nextVersion, CancellationToken cancellationToken)
    {
        if (game.Phase is not (Phase.Statements or Phase.Questioning or Phase.ClueRelease))
            return [];

        var payload = CasePayloadParser.Parse(await database.GameCases
            .Where(gameCase => gameCase.GameId == game.Id)
            .Select(gameCase => gameCase.PayloadJson)
            .SingleOrDefaultAsync(cancellationToken));
        var slot = IncidentRules.Due(game, payload);
        if (slot is null) return [];

        var incident = new GameIncident
        {
            Id = Guid.NewGuid(),
            GameId = game.Id,
            Round = game.Round,
            EventKey = slot.Event.Key,
            Kind = slot.Event.Kind,
            At = now
        };

        if (slot.Event.Kind == CaseEventKinds.Message)
        {
            var recipient = IncidentRules.Recipient(game, slot.Event.Key);
            if (recipient is null) return [];
            incident.RecipientId = recipient.UserId;
        }

        if (slot.Event.Kind == CaseEventKinds.Clue)
        {
            var key = IncidentRules.ClueKey(slot.Event.Key);
            if (!await database.GameClues.AnyAsync(clue => clue.GameId == game.Id && clue.ClueKey == key, cancellationToken))
            {
                database.GameClues.Add(new GameClue
                {
                    Id = Guid.NewGuid(),
                    GameId = game.Id,
                    ClueKey = key,
                    Round = game.Round,
                    Audience = ClueAudience.Public,
                    Body = slot.Event.Text,
                    ReleasedAt = now
                });
            }
        }

        database.GameIncidents.Add(incident);
        game.Incidents.Add(incident);

        return
        [
            new OutboxMessage
            {
                Audience = OutboxAudience.Public,
                EventType = GameEvents.PublicActionAdded,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    action = "incident",
                    gameId = game.Id,
                    round = game.Round,
                    stateVersion = nextVersion
                }, JsonOptions)
            }
        ];
    }
}
