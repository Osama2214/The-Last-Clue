namespace LastClue.Application.Interfaces;

public interface IAchievementService
{
    /// <summary>
    /// Awards the game's settings-version achievements its players now qualify for, counting
    /// completed games only. A cancelled or unfinished game awards nothing, and an achievement
    /// code is awarded at most once per player, so repeating the call is safe.
    /// </summary>
    /// <returns>The number of achievements awarded by this call.</returns>
    Task<int> EvaluateAsync(Guid gameId, CancellationToken cancellationToken = default);
}
