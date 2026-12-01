using LastClue.Application.Domain;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Evaluates a completed game against the achievement definitions frozen into its settings
/// version. Definitions are versioned, but the award is keyed by the stable code so a player is
/// never awarded the same achievement twice across settings versions.
/// </summary>
public interface IAchievementService
{
    /// <summary>
    /// Awards every achievement the players of a completed game have earned. A game that is not
    /// completed (for example a cancelled game) awards nothing. Returns the number of new awards.
    /// </summary>
    Task<int> EvaluateAsync(
        Game game,
        DateTime now,
        CancellationToken cancellationToken = default);
}
