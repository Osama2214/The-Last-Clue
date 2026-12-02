using LastClue.Application.Domain;

namespace LastClue.Application.Cases;

/// <summary>One published, validated variant available for fallback selection.</summary>
public sealed record CaseCandidate(
    Guid Id,
    string FamilyKey,
    string Language,
    int PlayerCount,
    string PayloadJson);

/// <summary>The result of fallback selection. A null variant means no valid case exists.</summary>
public sealed record FallbackSelection(bool Found, CaseCandidate? Variant)
{
    /// <summary>No candidate matched the room configuration.</summary>
    public static FallbackSelection NoValidCase() => new(false, null);

    /// <summary>A selected candidate.</summary>
    public static FallbackSelection From(CaseCandidate variant) => new(true, variant);
}

/// <summary>Selects a reviewed fallback case for a room.</summary>
public interface IFallbackCaseSelector
{
    /// <summary>
    /// Picks randomly among published validated variants for the language and player count,
    /// avoiding the room's most recently completed case family when alternatives exist.
    /// </summary>
    Task<FallbackSelection> SelectAsync(
        Guid roomId, string language, int playerCount, CancellationToken cancellationToken = default);
}

/// <summary>The immutable case snapshot handed from generation to activation.</summary>
public sealed record CaseSnapshot(
    string PayloadJson,
    CasePayload Payload,
    CaseSource Source,
    Guid? CaseVariantId);

/// <summary>Shared timing constants for the startup worker.</summary>
public static class GenerationBudget
{
    /// <summary>The total AI budget accepted at start, including queue delay and retries.</summary>
    public static readonly TimeSpan AiBudget = TimeSpan.FromSeconds(30);

    /// <summary>How long a worker lease is held before another worker may reclaim the job; longer than <see cref="AiBudget"/>.</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(45);

    /// <summary>Short backoff between provider attempts while budget remains.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>Maximum provider attempts inside one shared budget.</summary>
    public const int MaximumAttempts = 3;

    /// <summary>Maximum jobs claimed in one polling cycle.</summary>
    public const int BatchSize = 20;
}
