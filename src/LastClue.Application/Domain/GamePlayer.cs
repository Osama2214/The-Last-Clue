namespace LastClue.Application.Domain;

/// <summary>A player's assigned role and participation in one game.</summary>
public sealed class GamePlayer
{
    public Guid GameId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public GameRole Role { get; set; }
    public string? CharacterKey { get; set; }
    /// <summary>Private character instructions visible only to the assigned player.</summary>
    public string PrivateScript { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsArrested { get; set; }
    /// <summary>Whether the player has already used the reconnect grace period.</summary>
    public bool GraceUsed { get; set; }
    /// <summary>The UTC deadline for the current reconnect grace period.</summary>
    public DateTime? GraceUntil { get; set; }
    /// <summary>True while the open window was opened by a server restart, not by the player.</summary>
    public bool GraceFromRecovery { get; set; }
    /// <summary>How many quick reconnects have given the grace window back in this game.</summary>
    public int QuickReconnects { get; set; }
    public DateTime? DepartedAt { get; set; }
}
