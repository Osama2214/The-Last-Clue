namespace LastClue.Web.Configuration;

/// <summary>
/// Settings for the outbox dispatcher. Every value has a safe default, so the
/// "Outbox:Dispatcher" configuration section is optional.
/// </summary>
public sealed class OutboxDispatcherOptions
{
    /// <summary>
    /// Turns the hosted dispatcher off, for example in dedicated test hosts.
    /// Committed outbox rows simply wait until a dispatcher runs again.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// How long to wait after a cycle that found no pending messages.
    /// The task brief allows 250-500 ms; the default is 250 ms.
    /// </summary>
    public int PollIntervalMilliseconds { get; set; } = 250;

    /// <summary>Maximum number of messages dispatched per cycle.</summary>
    public int BatchSize { get; set; } = 50;
}
