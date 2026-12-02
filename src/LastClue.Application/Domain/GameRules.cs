namespace LastClue.Application.Domain;

/// <summary>Shared limits for a supported game configuration.</summary>
public static class GameRules
{
    public const int MinimumPlayers = 4;
    public const int MaximumPlayers = 8;
    public const int MaximumRounds = 3;
    public const int MaximumAccusations = 2;
    public const int MaximumAccusationsPerRound = 1;

    /// <summary>The single reconnect window each player receives per game, in seconds.</summary>
    public const int ReconnectGraceSeconds = 60;

    /// <summary>
    /// A reconnect this soon after the loss (a page refresh or a brief network drop) gives the
    /// grace window back instead of spending it.
    /// </summary>
    public const int QuickReconnectSeconds = 10;

    /// <summary>How many quick reconnects a player may have refunded in one game.</summary>
    public const int MaxQuickReconnects = 3;

    /// <summary>Returns the detective count for a supported lobby size.</summary>
    public static int DetectiveCount(int playerCount)
    {
        if (playerCount is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(playerCount), playerCount,
                "A game requires between four and eight players.");
        }

        return playerCount <= 5 ? 1 : 2;
    }
}
