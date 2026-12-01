namespace LastClue.Application.Gameplay;

/// <summary>
/// The server clock used by round progression and phase timing. Tests replace it with a
/// deterministic fake so transitions never depend on the wall clock of the test machine.
/// </summary>
public interface IClock
{
    /// <summary>The current UTC server time.</summary>
    DateTime UtcNow { get; }
}

/// <summary>Production clock backed by the system UTC time.</summary>
public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
