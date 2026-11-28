using LastClue.Application.Cases;

namespace LastClue.Application.GameState;

/// <summary>The accepted startup response returned by POST /rooms/{roomId}/start.</summary>
public sealed record StartResult(Guid GameId, Guid JobId, string Status);

/// <summary>Accepts one startup job per room and freezes the room for the game.</summary>
public interface IStartService
{
    /// <summary>
    /// Verifies the host, the ready roster and the case library, then creates the game and
    /// its durable generation job in one transaction. A repeated start returns the same job.
    /// </summary>
    Task<StartResult> StartAsync(
        Guid roomId, string hostUserId, Guid idempotencyKey, CancellationToken cancellationToken = default);
}

/// <summary>Processes due generation jobs in short, leased units of work.</summary>
public interface IGenerationJobProcessor
{
    /// <summary>Claims and processes due jobs. Returns the number of jobs attempted.</summary>
    Task<int> ProcessDueJobsAsync(CancellationToken cancellationToken = default);
}

/// <summary>The outcome of one activation attempt.</summary>
public enum ActivationStatus
{
    /// <summary>The snapshot, roles and clues were committed.</summary>
    Activated,

    /// <summary>Startup was abandoned and the room returned to the lobby.</summary>
    Cancelled,

    /// <summary>The worker no longer owned the job lease; its output was ignored.</summary>
    Stale
}

/// <summary>The result of one activation attempt.</summary>
public sealed record ActivationResult(ActivationStatus Status, Guid? GameId = null, string? Reason = null);

/// <summary>Activates a prepared case or cancels the startup safely.</summary>
public interface IActivationService
{
    /// <summary>
    /// Rechecks the locked roster and the worker lease, assigns roles, stores the immutable
    /// snapshot and clues, and sets the game Active in one transaction.
    /// </summary>
    Task<ActivationResult> ActivateAsync(
        Guid jobId, string leaseOwner, CaseSnapshot snapshot, CancellationToken cancellationToken = default);

    /// <summary>Cancels a startup job, clears the room's readiness and creates no scores.</summary>
    Task<ActivationResult> CancelAsync(
        Guid jobId, string leaseOwner, string reason, CancellationToken cancellationToken = default);
}
