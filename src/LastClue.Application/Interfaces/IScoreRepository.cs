using LastClue.Application.Domain;

namespace LastClue.Application.Interfaces;

/// <summary>Persists final score entries and the score events held until a game is finalized.</summary>
public interface IScoreRepository
{
    /// <summary>Reads a player's stored finalized score total.</summary>
    Task<long> GetTotalScoreAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Reads the finalized score rows of one game, ordered by user and event key.</summary>
    Task<IReadOnlyList<ScoreEntry>> GetGameScoreEntriesAsync(
        Guid gameId, CancellationToken cancellationToken = default);

    /// <summary>Reads the pending score rows of one game. They stay hidden until finalization.</summary>
    Task<IReadOnlyList<PendingScoreEvent>> GetPendingScoreEventsAsync(
        Guid gameId, CancellationToken cancellationToken = default);

    /// <summary>Tracks a finalized score entry for insertion.</summary>
    void AddScoreEntry(ScoreEntry scoreEntry);

    /// <summary>Tracks a pending score event for insertion.</summary>
    void AddPendingScoreEvent(PendingScoreEvent scoreEvent);

    /// <summary>Tracks pending score events for deletion.</summary>
    void RemovePendingScoreEvents(IEnumerable<PendingScoreEvent> scoreEvents);
}
