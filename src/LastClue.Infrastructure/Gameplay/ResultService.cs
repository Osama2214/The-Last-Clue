using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Application.Security;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Serves the terminal result to game members only. The solution is read from the private case
/// snapshot for a completed game and is never included for an active or cancelled game.
/// </summary>
internal sealed class ResultService(
    AppDbContext database,
    IScoreRepository scores,
    IGameAuthorization authorization) : IResultService
{
    public async Task<object> GetAsync(
        Guid gameId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        await authorization.RequirePlayerAccountAsync(userId, cancellationToken);

        var game = await database.Games.AsNoTracking()
            .Include(candidate => candidate.Players)
            .SingleOrDefaultAsync(candidate => candidate.Id == gameId, cancellationToken)
            ?? throw new NotFoundException();

        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();

        if (game.Status is GameStatus.Active or GameStatus.Starting)
            throw new ConflictException(DomainErrorCode.NotAvailable);

        var entries = await scores.GetGameScoreEntriesAsync(gameId, cancellationToken);
        var users = await LoadUsersAsync(game, cancellationToken);
        var players = BuildPlayers(game, entries, users);

        if (game.Status == GameStatus.Cancelled)
        {
            // A cancelled game never reveals the solution, so hide every role and character and
            // order by name instead of by role.
            var hidden = players
                .Select(entry => entry with { Role = string.Empty, CharacterKey = null })
                .OrderBy(entry => entry.Name ?? entry.UserId, StringComparer.Ordinal)
                .ThenBy(entry => entry.UserId, StringComparer.Ordinal)
                .ToArray();
            return new CancelledResultDto(
                game.Id,
                game.RoomId,
                game.Status.ToString(),
                game.CancellationReason ?? "The game was cancelled.",
                game.CompletedAt,
                0,
                hidden);
        }

        var gameCase = await database.GameCases.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.GameId == gameId, cancellationToken);
        var solution = CasePayloadParser.Parse(gameCase?.PayloadJson)?.Solution ?? string.Empty;
        var myTotal = entries.Where(entry => entry.UserId == player.UserId).Sum(entry => entry.Delta);

        return new CompletedResultDto(
            game.Id,
            game.RoomId,
            game.Status.ToString(),
            game.Outcome?.ToString() ?? string.Empty,
            solution,
            game.CompletedAt ?? DateTime.UnixEpoch,
            game.Round,
            player.UserId,
            myTotal,
            players);
    }

    private async Task<IReadOnlyDictionary<string, UserSummary>> LoadUsersAsync(
        Game game, CancellationToken cancellationToken)
    {
        var userIds = game.Players.Select(player => player.UserId).Distinct().ToArray();
        var users = await database.Users
            .AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .Select(user => new UserSummary(user.Id, user.DisplayName, user.AvatarSeed, user.IsBlocked))
            .ToListAsync(cancellationToken);
        return users.ToDictionary(user => user.Id, StringComparer.Ordinal);
    }

    private static IReadOnlyList<PlayerScoreDto> BuildPlayers(
        Game game,
        IReadOnlyList<ScoreEntry> entries,
        IReadOnlyDictionary<string, UserSummary> users)
    {
        return game.Players
            .OrderBy(player => player.Role == GameRole.Detective ? 0 : player.Role == GameRole.Criminal ? 1 : 2)
            .ThenBy(player => users.TryGetValue(player.UserId, out var user) ? user.DisplayName : player.UserId, StringComparer.Ordinal)
            .ThenBy(player => player.UserId, StringComparer.Ordinal)
            .Select(player =>
            {
                users.TryGetValue(player.UserId, out var user);
                var playerEntries = entries
                    .Where(entry => entry.UserId == player.UserId)
                    .OrderBy(entry => entry.EventKey, StringComparer.Ordinal)
                    .Select(entry => new ScoreEntryDto(entry.EventKey, entry.Delta))
                    .ToArray();
                return new PlayerScoreDto(
                    player.UserId,
                    user?.DisplayName ?? player.UserId,
                    user?.AvatarSeed,
                    player.Role.ToString(),
                    player.CharacterKey,
                    playerEntries.Sum(entry => entry.Delta),
                    playerEntries);
            })
            .ToArray();
    }
}
