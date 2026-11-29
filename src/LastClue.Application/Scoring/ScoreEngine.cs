using LastClue.Application.Domain;
using LastClue.Application.Settings;

namespace LastClue.Application.Scoring;

/// <summary>A game event that changes scores.</summary>
public abstract record ScoreEvent;

/// <summary>The detectives arrested the criminal in the given round (1-3).</summary>
public sealed record CriminalArrested(int Round) : ScoreEvent;

/// <summary>The detectives arrested an innocent player in the given round (1-3).</summary>
public sealed record InnocentArrested(int Round, string ArrestedUserId) : ScoreEvent;

/// <summary>The criminal won: two wrong arrests, or round three ended without a catch.</summary>
public sealed record CriminalEscaped : ScoreEvent;

/// <summary>The game was cancelled; nobody scores.</summary>
public sealed record GameCancelled : ScoreEvent;

/// <summary>
/// Turns a game event into pending score rows using the game's frozen scoring settings.
/// Pure: it reads only its arguments. Players with no change get no row.
/// </summary>
public static class ScoreEngine
{
    public static IReadOnlyList<PendingScoreEvent> Calculate(
        Guid gameId, IReadOnlyCollection<GamePlayer> players, ScoreEvent scoreEvent, ScoringSettings scoring)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(scoreEvent);
        ArgumentNullException.ThrowIfNull(scoring);

        var rows = new List<PendingScoreEvent>();
        void Add(string userId, string key, int delta)
        {
            if (delta != 0)
                rows.Add(new PendingScoreEvent { Id = Guid.NewGuid(), GameId = gameId, UserId = userId, EventKey = key, Delta = delta });
        }

        switch (scoreEvent)
        {
            case CriminalArrested caught:
            {
                RequireRound(caught.Round);
                var key = $"arrest-r{caught.Round}-criminal";
                var detectiveDelta = scoring.DetectiveCatch
                    + (caught.Round < GameRules.MaximumRounds ? scoring.DetectiveEarlyCatchBonus : 0);
                foreach (var player in players)
                {
                    switch (player.Role)
                    {
                        case GameRole.Detective:
                            Add(player.UserId, key, detectiveDelta);
                            break;
                        case GameRole.Criminal:
                            Add(player.UserId, key, scoring.CriminalCaught);
                            break;
                        case GameRole.Innocent when IsStillActive(player):
                            Add(player.UserId, key, scoring.ActiveInnocentOnCatch);
                            break;
                    }
                }
                break;
            }
            case InnocentArrested wrong:
            {
                RequireRound(wrong.Round);
                var key = $"arrest-r{wrong.Round}-innocent";
                foreach (var player in players)
                {
                    if (player.Role == GameRole.Detective)
                        Add(player.UserId, key, scoring.DetectiveWrongArrest);
                    else if (player.Role == GameRole.Criminal)
                        Add(player.UserId, key, scoring.CriminalWrongArrest);
                    else if (player.UserId == wrong.ArrestedUserId)
                        Add(player.UserId, key, scoring.ArrestedInnocent);
                }
                break;
            }
            case CriminalEscaped:
                foreach (var player in players)
                {
                    if (player.Role == GameRole.Detective)
                        Add(player.UserId, "criminal-escaped", scoring.DetectiveCriminalEscapes);
                    else if (player.Role == GameRole.Criminal)
                        Add(player.UserId, "criminal-escaped", scoring.CriminalEscapes);
                }
                break;
            case GameCancelled:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scoreEvent), scoreEvent.GetType().Name, "Unknown score event.");
        }

        return rows;
    }

    // Arrested or departed innocents do not get the catch bonus.
    private static bool IsStillActive(GamePlayer player) =>
        player.IsActive && !player.IsArrested && player.DepartedAt is null;

    private static void RequireRound(int round)
    {
        if (round is < 1 or > GameRules.MaximumRounds)
            throw new ArgumentOutOfRangeException(nameof(round), round, "Rounds run from one to three.");
    }
}
