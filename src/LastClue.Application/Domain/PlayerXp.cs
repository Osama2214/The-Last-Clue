namespace LastClue.Application.Domain;

/// <summary>The XP one player earned in one completed game, with the reasons as JSON lines.</summary>
public sealed class PlayerXp
{
    public Guid Id { get; set; }
    public Guid GameId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public int Amount { get; set; }
    public string BreakdownJson { get; set; } = "[]";
    public DateTime AwardedAt { get; set; }
}
