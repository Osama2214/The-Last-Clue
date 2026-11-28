namespace LastClue.Application.Cases;

/// <summary>
/// Shared rules for a case payload. A case always describes the suspects only:
/// detectives are assigned by the game and never appear in the case file.
/// </summary>
public static class CaseRules
{
    /// <summary>The two supported case languages.</summary>
    public static readonly IReadOnlySet<string> Languages = new HashSet<string>(StringComparer.Ordinal) { "en", "ar" };

    /// <summary>The supported player counts and the number of suspect characters each one needs.</summary>
    public static readonly IReadOnlyDictionary<int, int> SuspectCounts = new Dictionary<int, int>
    {
        [4] = 3,
        [5] = 4,
        [6] = 4,
        [7] = 5,
        [8] = 6
    };

    public const int MinimumPlayers = 4;
    public const int MaximumPlayers = 8;
    public const int MaximumClueBodyLength = 2000;
    public const int MaximumTimelineEntries = 60;
    public const int MaximumClueCount = 120;

    /// <summary>Returns the detective count for a supported player count.</summary>
    public static int DetectiveCount(int playerCount) => playerCount <= 5 ? 1 : 2;

    /// <summary>Returns the suspect count for a supported player count.</summary>
    public static int SuspectCount(int playerCount) => playerCount - DetectiveCount(playerCount);

    /// <summary>True when the player count is one of the supported room sizes.</summary>
    public static bool IsSupportedPlayerCount(int playerCount) =>
        playerCount is >= MinimumPlayers and <= MaximumPlayers;

    /// <summary>True when the language code is one of the supported case languages.</summary>
    public static bool IsSupportedLanguage(string? language) =>
        language is not null && Languages.Contains(language);
}
