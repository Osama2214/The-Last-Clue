namespace LastClue.Workers.Gameplay;

/// <summary>Settings for the phase-timer hosted worker.</summary>
public sealed class PhaseTimerWorkerOptions
{
    /// <summary>Turns the hosted worker off, for example in dedicated test hosts.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often to scan for expired phases. Defaults to one second.</summary>
    public int PollIntervalMilliseconds { get; set; } = 1000;
}
