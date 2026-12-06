using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Application.Security;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Loads the game and chooses exactly one audience builder. Non-members receive 404; an
/// administrator who is not a member receives the monitoring view without secrets.
/// </summary>
internal sealed class GameStateService(
    AppDbContext database,
    IStateViewBuilder builder,
    IGameAuthorization authorization,
    TimeProvider clock) : IGameStateService
{
    public async Task<object> GetAsync(
        Guid gameId, string userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        await authorization.RequirePlayerAccountAsync(userId, cancellationToken);

        var game = await database.Games.AsNoTracking()
            .Include(candidate => candidate.Players)
            .Include(candidate => candidate.Clues)
            .Include(candidate => candidate.Statements)
            .Include(candidate => candidate.Questions)
            .Include(candidate => candidate.Votes)
            .Include(candidate => candidate.Arrests)
            .Include(candidate => candidate.Trials)
            .Include(candidate => candidate.Investigations)
            .Include(candidate => candidate.Incidents)
            // One joined query multiplies rows (players x clues x statements x questions x votes)
            // and got slower every round; separate queries keep the read flat.
            .AsSplitQuery()
            .SingleOrDefaultAsync(candidate => candidate.Id == gameId, cancellationToken)
            ?? throw new NotFoundException();

        var gameCase = await database.GameCases.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.GameId == gameId, cancellationToken);

        var language = await database.Rooms.AsNoTracking()
            .Where(room => room.Id == game.RoomId)
            .Select(room => room.Language)
            .SingleOrDefaultAsync(cancellationToken);

        if (language is null)
            throw new NotFoundException();

        var userIds = game.Players.Select(player => player.UserId).Distinct().ToArray();
        var users = await database.Users
            .Where(user => userIds.Contains(user.Id))
            .Select(user => new UserSummary(user.Id, user.DisplayName, user.AvatarSeed, user.IsBlocked))
            .ToListAsync(cancellationToken);

        var recipients = await database.ClueRecipients.AsNoTracking()
            .Where(recipient => recipient.GameId == gameId)
            .ToListAsync(cancellationToken);

        var data = new GameStateData(game, gameCase, language, users, recipients);
        var now = clock.GetUtcNow().UtcDateTime;
        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId);

        if (player is null)
            return isAdmin ? builder.BuildAdmin(data, now) : throw new NotFoundException();

        if (game.Status == GameStatus.Starting)
            return builder.BuildPublic(data, now);

        if (player.IsActive && !player.IsArrested && player.DepartedAt is null)
        {
            return player.Role switch
            {
                GameRole.Detective => builder.BuildDetective(data, player, now),
                GameRole.Criminal => builder.BuildCriminal(data, player, now),
                _ => builder.BuildSuspect(data, player, now)
            };
        }

        return builder.BuildSpectator(data, player, now);
    }
}