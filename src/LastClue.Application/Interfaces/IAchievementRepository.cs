using LastClue.Application.Domain;

namespace LastClue.Application.Interfaces;

/// <summary>One completed game a user participated in, used to evaluate achievement metrics.</summary>
public sealed record CompletedGameRoleRow(
    string UserId,
    Outcome Outcome,
    GameRole Role,
    int AccusationsUsed = 0,
    DateTime CompletedAt = default,
    int Points = 0,
    bool HadBlackout = false,
    bool UsedTip = false,
    int ContradictionsFound = 0,
    bool UsedAbility = false)
{
    /// <summary>The player's side won: the criminal on a criminal win, everyone else on a detectives' win.</summary>
    public bool Won => Role == GameRole.Criminal ? Outcome == Outcome.CriminalWin : Outcome == Outcome.DetectivesWin;
}

/// <summary>
/// Reads and writes the versioned achievement definitions, the completed-game history used for
/// criteria, and the player awards. A stable achievement code is the duplicate guard across
/// settings versions.
/// </summary>
public interface IAchievementRepository
{
    /// <summary>Reads the definitions frozen into one settings version.</summary>
    Task<IReadOnlyList<AchievementDefinition>> GetDefinitionsAsync(
        Guid settingsVersionId, CancellationToken cancellationToken = default);

    /// <summary>Reads the achievements a player already owns.</summary>
    Task<IReadOnlyList<PlayerAchievement>> GetPlayerAchievementsAsync(
        string userId, CancellationToken cancellationToken = default);

    /// <summary>Reads the completed games of the given users with their role and outcome.</summary>
    Task<IReadOnlyList<CompletedGameRoleRow>> GetCompletedGameHistoryAsync(
        IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default);

    /// <summary>Tracks a player achievement for insertion.</summary>
    void AddAchievement(PlayerAchievement achievement);
}
