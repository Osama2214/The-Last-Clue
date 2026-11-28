namespace LastClue.Application.Domain;

/// <summary>A durable request to prepare a case for a game.</summary>
public sealed class GenerationJob
{
    public Guid Id { get; set; }
    public Guid GameId { get; set; }
    public Guid RequestId { get; set; }
    public JobStatus Status { get; set; }
    /// <summary>The overall deadline for AI generation.</summary>
    public DateTime DeadlineAt { get; set; }
    /// <summary>The UTC time at which another worker may reclaim this job.</summary>
    public DateTime? LeaseUntil { get; set; }
    /// <summary>The worker instance that currently owns the lease, or null when unleased.</summary>
    public string? LeaseOwner { get; set; }
    public int Attempts { get; set; }
    public string? LastErrorCode { get; set; }
    /// <summary>Milliseconds spent waiting for the AI provider, including retries.</summary>
    public int AiWaitMs { get; set; }
    /// <summary>Milliseconds spent loading and validating the local fallback case.</summary>
    public int LocalLoadMs { get; set; }
}
