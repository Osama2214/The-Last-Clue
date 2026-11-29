using LastClue.Application.Gameplay;

namespace LastClue.Infrastructure.Tests;

/// <summary>Deterministic server clock for phase-timer and action tests.</summary>
public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = DateTime.UtcNow;
}
