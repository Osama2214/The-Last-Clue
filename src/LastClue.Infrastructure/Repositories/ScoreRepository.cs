using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Repositories;

internal sealed class ScoreRepository(AppDbContext database) : IScoreRepository
{
    public Task<long> GetTotalScoreAsync(string userId, CancellationToken cancellationToken) =>
        database.ScoreEntries.Where(entry => entry.UserId == userId)
            .SumAsync(entry => (long)entry.Delta, cancellationToken);

    public async Task<IReadOnlyList<ScoreEntry>> GetGameScoreEntriesAsync(
        Guid gameId, CancellationToken cancellationToken)
    {
        return await database.ScoreEntries
            .AsNoTracking()
            .Where(entry => entry.GameId == gameId)
            .OrderBy(entry => entry.UserId)
            .ThenBy(entry => entry.EventKey)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PendingScoreEvent>> GetPendingScoreEventsAsync(
        Guid gameId, CancellationToken cancellationToken)
    {
        return await database.PendingScoreEvents
            .AsNoTracking()
            .Where(scoreEvent => scoreEvent.GameId == gameId)
            .OrderBy(scoreEvent => scoreEvent.EventKey)
            .ToListAsync(cancellationToken);
    }

    public void AddScoreEntry(ScoreEntry scoreEntry) => database.ScoreEntries.Add(scoreEntry);

    public void AddPendingScoreEvent(PendingScoreEvent scoreEvent) =>
        database.PendingScoreEvents.Add(scoreEvent);

    public void RemovePendingScoreEvents(IEnumerable<PendingScoreEvent> scoreEvents) =>
        database.PendingScoreEvents.RemoveRange(scoreEvents);
}
