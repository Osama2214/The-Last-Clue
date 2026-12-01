namespace LastClue.Application.Gameplay;

/// <summary>A startup recovery report. Counts are informational and contain no secrets.</summary>
public sealed record RecoveryReport(
    int StartingGames,
    int ActiveGames,
    int GamesCancelled,
    int JobsRequeued,
    int PresenceChanges,
    int UnsentOutboxMessages,
    int TransitionsApplied);

/// <summary>
/// Reloads unfinished jobs, games, presence and deadlines before any worker starts. It never
/// reassigns roles, repeats clue events or awards scores twice; unsafe state is cancelled
/// without points.
/// </summary>
public interface IRecoveryService
{
    Task<RecoveryReport> RecoverAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Coordinates startup ordering: polling workers wait for the recovery attempt to finish before
/// their first cycle. The gate is completed even when recovery fails, so a database outage at
/// startup cannot deadlock the workers.
/// </summary>
public interface IRecoveryGate
{
    Task WaitAsync(CancellationToken cancellationToken = default);

    void Complete();
}

/// <summary>Default single-completion gate used by the web host.</summary>
public sealed class RecoveryGate : IRecoveryGate
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WaitAsync(CancellationToken cancellationToken = default) =>
        _completion.Task.WaitAsync(cancellationToken);

    public void Complete() => _completion.TrySetResult();
}
