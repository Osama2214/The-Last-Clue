using LastClue.Application.Cases;
using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>When one of the case's events fires: its round and the phase that opens it.</summary>
public sealed record IncidentSlot(CaseEvent Event, byte Round, Phase Phase);

/// <summary>
/// The random events of a game. Each game draws its own plan from its id, so the plan is the same
/// on every server and needs no storage: up to two of the three rounds get one event each, at the
/// start of a random play phase. A game never knows in advance which rounds are quiet.
/// </summary>
public static class IncidentRules
{
    public const int EventsPerGame = 2;
    private static readonly Phase[] Phases = [Phase.Statements, Phase.Questioning, Phase.ClueRelease];

    public static IReadOnlyList<IncidentSlot> Plan(Guid gameId, CasePayload? payload)
    {
        var events = payload?.Events;
        if (events is null || events.Count == 0) return [];

        var random = Seeded(gameId, 0);
        var rounds = new[] { 1, 2, 3 }
            .Where(round => events.Any(entry => entry.Round == round))
            .OrderBy(_ => random.Next())
            .Take(EventsPerGame)
            .Order();
        return rounds
            .Select(round =>
            {
                var candidates = events.Where(entry => entry.Round == round).ToArray();
                return new IncidentSlot(
                    candidates[random.Next(candidates.Length)],
                    (byte)round,
                    Phases[random.Next(Phases.Length)]);
            })
            .ToArray();
    }

    /// <summary>The slot due when the game enters its current round and phase, if any.</summary>
    public static IncidentSlot? Due(Game game, CasePayload? payload) =>
        Plan(game.Id, payload).FirstOrDefault(slot => slot.Round == game.Round && slot.Phase == game.Phase
            && !game.Incidents.Any(incident => incident.EventKey == slot.Event.Key));

    /// <summary>Who an anonymous message reaches: a player in play who is not the criminal.</summary>
    public static GamePlayer? Recipient(Game game, string eventKey)
    {
        var candidates = game.Players
            .Where(player => player.Role != GameRole.Criminal && player.IsActive && !player.IsArrested && player.DepartedAt is null)
            .OrderBy(player => player.UserId, StringComparer.Ordinal)
            .ToArray();
        if (candidates.Length == 0) return null;
        return candidates[Seeded(game.Id, eventKey.Length + 7).Next(candidates.Length)];
    }

    /// <summary>A blackout this round costs the detectives one investigation move.</summary>
    public static bool BlackoutThisRound(Game game) =>
        game.Incidents.Any(incident => incident.Round == game.Round && incident.Kind == CaseEventKinds.Blackout);

    public static string ClueKey(string eventKey) => "event-" + eventKey;

    private static Random Seeded(Guid gameId, int salt)
    {
        var bytes = gameId.ToByteArray();
        return new Random(BitConverter.ToInt32(bytes, 0) ^ BitConverter.ToInt32(bytes, 12) ^ salt);
    }
}
