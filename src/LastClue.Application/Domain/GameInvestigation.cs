namespace LastClue.Application.Domain;

/// <summary>
/// One investigation move: a detective's examine, link or timeline check, the criminal's doubt
/// or anonymous tip, or a suspect's character ability. Results are read from the case on view,
/// so the row keeps only what was chosen and whether it found something.
/// </summary>
public sealed class GameInvestigation
{
    public Guid Id { get; set; }
    public Guid GameId { get; set; }
    public byte Round { get; set; }
    public string ActorId { get; set; } = string.Empty;

    /// <summary>One of <see cref="Gameplay.InvestigationKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>A clue key, two clue keys joined by '|', or a timeline time.</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>The player an anonymous tip points at.</summary>
    public string? TargetId { get; set; }

    /// <summary>The tip's text.</summary>
    public string? Text { get; set; }

    public bool Found { get; set; }
    public DateTime At { get; set; }
}
