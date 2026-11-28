namespace LastClue.Workers.Generation;

/// <summary>Settings for the lease-based generation worker.</summary>
public sealed class GenerationWorkerOptions
{
    /// <summary>Turns the hosted worker off, for example in dedicated test hosts.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long to wait after a cycle that found no due jobs.</summary>
    public int PollIntervalMilliseconds { get; set; } = 500;
}
