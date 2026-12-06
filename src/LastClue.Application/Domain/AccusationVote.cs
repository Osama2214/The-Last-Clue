namespace LastClue.Application.Domain;

/// <summary>A detective's final choice of suspect for a round.</summary>
public sealed class AccusationVote
{
    public Guid GameId { get; set; }
    public byte Round { get; set; }
    public string DetectiveId { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }
    /// <summary>The clue keys the detective attached as evidence, as a JSON array.</summary>
    public string? EvidenceJson { get; set; }
    /// <summary>The detective's one-line reason.</summary>
    public string? Reason { get; set; }
}
