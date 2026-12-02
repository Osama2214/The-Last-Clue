using LastClue.Application.Domain;
using LastClue.Application.Settings;

namespace LastClue.Application.Gameplay;

/// <summary>The scoring scenarios the game can produce.</summary>
public enum ScoreEventKind
{
    /// <summary>The criminal was arrested. Detectives score, the criminal loses, active innocents gain.</summary>
    CriminalArrested,

    /// <summary>An innocent was arrested. Detectives lose, the criminal gains, the arrested innocent loses.</summary>
    InnocentArrested,

    /// <summary>The criminal was never caught. Detectives lose, the criminal gains, innocents score nothing.</summary>
    CriminalWins,

    /// <summary>The game was cancelled. No score event is produced.</summary>
    Cancelled
}

/// <summary>
/// One scoring input. <see cref="EventKey"/> is the stable ledger key that prevents a repeated
/// arrest or finalization from scoring the same event twice.
/// </summary>
public sealed record ScoreEvent(ScoreEventKind Kind, byte Round, string? ArrestedUserId = null)
{
    public string EventKey => ScoreEventKeys.For(Kind, Round);
}

/// <summary>Stable score-event keys. The keys are part of the stored ledger, so never rename them.</summary>
public static class ScoreEventKeys
{
    public const string CriminalWin = "criminal-win";

    public static string For(ScoreEventKind kind, byte round) => kind switch
    {
        ScoreEventKind.CriminalArrested => $"arrest-r{round}-criminal",
        ScoreEventKind.InnocentArrested => $"arrest-r{round}-innocent",
        ScoreEventKind.CriminalWins => CriminalWin,
        _ => string.Empty
    };
}

/// <summary>
/// Pure scoring rules. Every number comes from the game's frozen settings snapshot, so an admin
/// change affects new games only. The engine returns pending rows; the caller stores them and the
/// finalization transaction copies them to the public ledger exactly once.
/// </summary>
public static class ScoreEngine
{
    /// <summary>
    /// Turns one scoring event into pending score rows for the players it affects. Players whose
    /// delta is zero (for example an innocent during a criminal win) receive no row.
    /// </summary>
    public static IReadOnlyList<PendingScoreEvent> Calculate(
        Guid gameId,
        IReadOnlyList<GamePlayer> players,
        ScoreEvent scoreEvent,
        GameSettings settings)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(scoreEvent);
        ArgumentNullException.ThrowIfNull(settings);
        if (gameId == Guid.Empty)
            throw new ArgumentException("A score event requires a game ID.", nameof(gameId));

        var scoring = settings.Scoring;
        var rows = new List<PendingScoreEvent>();

        switch (scoreEvent.Kind)
        {
            case ScoreEventKind.CriminalArrested:
                RequireRound(scoreEvent.Round);
                var detectiveCatch = scoring.DetectiveCatch
                    + (scoreEvent.Round <= 2 ? scoring.DetectiveEarlyCatchBonus : 0);
                Add(rows, gameId, scoreEvent.EventKey, Active(players, GameRole.Detective), detectiveCatch);
                Add(rows, gameId, scoreEvent.EventKey, players.Where(player => player.Role == GameRole.Criminal),
                    scoring.CriminalCaught);
                Add(rows, gameId, scoreEvent.EventKey, Active(players, GameRole.Innocent), scoring.ActiveInnocentOnCatch);
                break;

            case ScoreEventKind.InnocentArrested:
                RequireRound(scoreEvent.Round);
                if (string.IsNullOrWhiteSpace(scoreEvent.ArrestedUserId))
                    throw new ArgumentException("An innocent arrest requires the arrested user ID.", nameof(scoreEvent));
                Add(rows, gameId, scoreEvent.EventKey, Active(players, GameRole.Detective), scoring.DetectiveWrongArrest);
                Add(rows, gameId, scoreEvent.EventKey, players.Where(player => player.Role == GameRole.Criminal),
                    scoring.CriminalWrongArrest);
                Add(rows, gameId, scoreEvent.EventKey,
                    players.Where(player => string.Equals(player.UserId, scoreEvent.ArrestedUserId, StringComparison.Ordinal)),
                    scoring.ArrestedInnocent);
                break;

            case ScoreEventKind.CriminalWins:
                Add(rows, gameId, scoreEvent.EventKey, Active(players, GameRole.Detective), scoring.DetectiveCriminalEscapes);
                Add(rows, gameId, scoreEvent.EventKey, players.Where(player => player.Role == GameRole.Criminal),
                    scoring.CriminalEscapes);
                break;

            case ScoreEventKind.Cancelled:
                return [];

            default:
                throw new ArgumentOutOfRangeException(nameof(scoreEvent), scoreEvent.Kind, "Unknown score event.");
        }

        return rows;
    }

    private static IEnumerable<GamePlayer> Active(IEnumerable<GamePlayer> players, GameRole role) =>
        players.Where(player => player.Role == role && IsActive(player));

    /// <summary>
    /// A player is eligible for an active-participant reward only while still active: arrested and
    /// departed players never receive the innocent catch bonus.
    /// </summary>
    private static bool IsActive(GamePlayer player) =>
        player.IsActive && !player.IsArrested && player.DepartedAt is null;

    private static void Add(
        List<PendingScoreEvent> rows,
        Guid gameId,
        string eventKey,
        IEnumerable<GamePlayer> players,
        int delta)
    {
        if (delta == 0)
            return;

        foreach (var player in players)
        {
            rows.Add(new PendingScoreEvent
            {
                Id = Guid.NewGuid(),
                GameId = gameId,
                UserId = player.UserId,
                EventKey = eventKey,
                Delta = delta
            });
        }
    }

    private static void RequireRound(byte round)
    {
        if (round is < 1 or > GameRules.MaximumRounds)
            throw new ArgumentOutOfRangeException(nameof(round), round, "A score event requires a round between 1 and 3.");
    }
}
