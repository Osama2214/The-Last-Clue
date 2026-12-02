using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Releases the current round's scheduled clues exactly once. Public clues go to the game
/// group; private clues create a ClueRecipients row and one private event for each active
/// eligible player. A spectator is never a recipient of a newly released private clue.
/// </summary>
internal sealed class ClueReleaseService(AppDbContext database, IOutboxWriter outbox) : IClueReleaseService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<int> ReleaseCurrentRoundAsync(
        Game game,
        long stateVersion,
        DateTime now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);

        var clues = await database.GameClues
            .Where(clue => clue.GameId == game.Id && clue.Round == game.Round && clue.ReleasedAt == null)
            .OrderBy(clue => clue.Round)
            .ThenBy(clue => clue.ClueKey)
            .ToListAsync(cancellationToken);

        if (clues.Count == 0)
        {
            return 0;
        }

        var players = await database.GamePlayers
            .Where(player => player.GameId == game.Id)
            .ToListAsync(cancellationToken);

        var released = 0;
        foreach (var clue in clues)
        {
            clue.ReleasedAt = now;
            released++;

            if (clue.Audience == ClueAudience.Public)
            {
                outbox.AddGame(game.Id, stateVersion, GameEvents.ClueReleased, Payload(game, clue, now, stateVersion));
                continue;
            }

            foreach (var player in EligibleRecipients(players, clue))
            {
                var alreadyRecipient = await database.ClueRecipients.AnyAsync(recipient =>
                    recipient.GameId == game.Id
                    && recipient.ClueId == clue.Id
                    && recipient.UserId == player.UserId, cancellationToken);
                if (alreadyRecipient)
                {
                    continue;
                }

                database.ClueRecipients.Add(new ClueRecipient
                {
                    GameId = game.Id,
                    ClueId = clue.Id,
                    UserId = player.UserId,
                    AvailableAt = now
                });
                outbox.AddPrivate(
                    game.Id, player.UserId, stateVersion, GameEvents.ClueReleased,
                    Payload(game, clue, now, stateVersion));
            }
        }

        return released;
    }

    private static IEnumerable<GamePlayer> EligibleRecipients(IReadOnlyList<GamePlayer> players, GameClue clue)
    {
        IEnumerable<GamePlayer> candidates = clue.Audience switch
        {
            ClueAudience.Detectives => players.Where(player => player.Role == GameRole.Detective),
            ClueAudience.Character => players.Where(player =>
                string.Equals(player.CharacterKey, clue.CharacterKey, StringComparison.Ordinal)),
            _ => Enumerable.Empty<GamePlayer>()
        };

        return candidates.Where(player =>
            player.IsActive && !player.IsArrested && player.DepartedAt is null);
    }

    private static string Payload(Game game, GameClue clue, DateTime releasedAt, long stateVersion) =>
        JsonSerializer.Serialize(new
        {
            gameId = game.Id,
            clueKey = clue.ClueKey,
            round = clue.Round,
            audience = clue.Audience.ToString(),
            body = clue.Body,
            releasedAt,
            stateVersion
        }, JsonOptions);
}
