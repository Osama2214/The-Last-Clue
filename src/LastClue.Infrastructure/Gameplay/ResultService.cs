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
            .Include(candidate => candidate.Statements)
            .Include(candidate => candidate.Questions)
            .Include(candidate => candidate.Votes)
            .Include(candidate => candidate.Arrests)
            .Include(candidate => candidate.Clues)
            .AsSplitQuery()
            .SingleOrDefaultAsync(candidate => candidate.Id == gameId, cancellationToken)
            ?? throw new NotFoundException();

        var player = game.Players.SingleOrDefault(candidate => candidate.UserId == userId)
            ?? throw new NotFoundException();

        if (game.Status is GameStatus.Active or GameStatus.Starting)
            throw new ConflictException(DomainErrorCode.NotAvailable);

        var entries = await scores.GetGameScoreEntriesAsync(gameId, cancellationToken);
        var users = await LoadUsersAsync(game, cancellationToken);
        var players = BuildPlayers(game, entries, users, null);

        if (game.Status == GameStatus.Cancelled)
        {
            // A cancelled game never reveals the solution, so hide every role and character and
            // order by name instead of by role.
            var hidden = players
                .Select(entry => entry with { Role = string.Empty, CharacterKey = null, CharacterName = null, CharacterRole = null })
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
        var payload = CasePayloadParser.Parse(gameCase?.PayloadJson);
        var names = CaseNames.For(payload, game.Players.Select(member =>
            (member.CharacterKey, users.TryGetValue(member.UserId, out var user) ? user.DisplayName : null)));
        var solution = names.Apply(payload?.Solution);
        var myTotal = entries.Where(entry => entry.UserId == player.UserId).Sum(entry => entry.Delta);
        var characters = (payload?.Characters ?? [])
            .Where(character => !string.IsNullOrWhiteSpace(character.Key))
            .GroupBy(character => character.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        players = BuildPlayers(game, entries, users, characters);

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
            players,
            (payload?.Timeline ?? [])
                .Select(entry => new TimelineEntryDto(entry.Time, names.Apply(entry.Event)))
                .ToArray(),
            game.Clues
                .Where(clue => clue.ReleasedAt is not null && clue.Audience != ClueAudience.Character)
                .OrderBy(clue => clue.Round)
                .ThenBy(clue => clue.ReleasedAt)
                .ThenBy(clue => clue.ClueKey, StringComparer.Ordinal)
                .Select(clue => new RevealedClueDto(clue.Round, clue.Audience.ToString(), names.Apply(clue.Body)))
                .ToArray(),
            BuildStats(game));
    }

    /// <summary>What each player did, for the closing awards: words written, questions, votes, arrests.</summary>
    private static IReadOnlyList<PlayerStatsDto> BuildStats(Game game)
    {
        var criminalId = game.Players.FirstOrDefault(player => player.Role == GameRole.Criminal)?.UserId;
        static int Words(string? text) =>
            string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        return game.Players.Select(player =>
        {
            var id = player.UserId;
            var words = game.Statements.Where(statement => statement.AuthorId == id).Sum(statement => Words(statement.Text))
                + game.Questions.Where(question => question.TargetId == id).Sum(question => Words(question.AnswerText))
                + game.Questions.Where(question => question.DetectiveId == id).Sum(question => Words(question.Text));
            var hit = criminalId is null ? null : game.Votes
                .Where(vote => vote.DetectiveId == id && vote.TargetId == criminalId)
                .Select(vote => (int?)vote.Round)
                .Min();
            return new PlayerStatsDto(
                id,
                words,
                game.Statements.Count(statement => statement.AuthorId == id),
                game.Questions.Count(question => question.DetectiveId == id),
                game.Questions.Count(question => question.TargetId == id),
                game.Questions.Count(question => question.TargetId == id && question.AnswerText is null),
                hit,
                game.Arrests.Any(arrest => arrest.TargetId == id));
        }).ToArray();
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
        IReadOnlyDictionary<string, UserSummary> users,
        IReadOnlyDictionary<string, CaseCharacter>? characters)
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
                    playerEntries,
                    player.CharacterKey is not null && characters?.TryGetValue(player.CharacterKey, out var character) == true ? character.Name : null,
                    player.CharacterKey is not null && characters?.TryGetValue(player.CharacterKey, out var described) == true ? described.RoleDescription : null);
            })
            .ToArray();
    }
}
