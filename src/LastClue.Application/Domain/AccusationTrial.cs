namespace LastClue.Application.Domain;

/// <summary>Where a round's trial stands.</summary>
public enum TrialStage : byte
{
    /// <summary>The accused defends; everyone else may post one short note.</summary>
    Discussion = 0,

    /// <summary>Everyone but the accused and the detectives votes guilty or not guilty.</summary>
    Voting = 1,

    /// <summary>The verdict is in: the accused was arrested, or the majority rejected the accusation.</summary>
    Closed = 2
}

/// <summary>
/// The trial that follows a detective accusation: at most one per round. The detectives' agreed
/// target and evidence open it; the accused's defense and the others' notes come during the
/// discussion; then the table votes and the majority decides (a tie keeps the detectives' call).
/// Notes and ballots live in JSON columns: every write runs under the game lock.
/// </summary>
public sealed class AccusationTrial
{
    public Guid GameId { get; set; }
    public byte Round { get; set; }
    public string TargetId { get; set; } = string.Empty;
    /// <summary>The clue keys the detectives attached, as a JSON array.</summary>
    public string EvidenceJson { get; set; } = "[]";
    /// <summary>The detectives' short reasons, one line each.</summary>
    public string? Reason { get; set; }
    public TrialStage Stage { get; set; }
    public DateTime FiledAt { get; set; }
    /// <summary>The defense and the notes, as a JSON array of <c>TrialNote</c>.</summary>
    public string NotesJson { get; set; } = "[]";
    /// <summary>The ballots, as a JSON array of <c>TrialBallot</c>. Who voted how stays on the server.</summary>
    public string BallotsJson { get; set; } = "[]";
    public bool? Guilty { get; set; }
    public byte GuiltyVotes { get; set; }
    public byte InnocentVotes { get; set; }
    public DateTime? ResolvedAt { get; set; }
}
