namespace LastClue.Application.Cases;

/// <summary>
/// The fictional case request sent to the provider. It carries no account data. A repair request
/// also carries the provider's previous case and the problems found in it, so the next attempt
/// fixes that case instead of starting over.
/// </summary>
public sealed record CaseRequest(
    string Language,
    int PlayerCount,
    string? PreviousJson = null,
    IReadOnlyList<string>? Problems = null)
{
    public bool IsRepair => PreviousJson is not null && Problems is { Count: > 0 };
}

/// <summary>The failure kinds the startup worker maps to a fallback case.</summary>
public enum ProviderFailureKind
{
    /// <summary>The provider exceeded the remaining shared budget.</summary>
    Timeout,

    /// <summary>The provider rejected the call for quota reasons.</summary>
    Quota,

    /// <summary>The provider returned output that is not a valid case.</summary>
    InvalidOutput,

    /// <summary>The provider is disabled, unconfigured or known to be unavailable.</summary>
    Outage
}

/// <summary>The result of one provider attempt.</summary>
public sealed record ProviderResult(bool Success, string? Json, ProviderFailureKind? Failure, string? Detail = null)
{
    /// <summary>Builds a successful result carrying raw case JSON.</summary>
    public static ProviderResult Ok(string json) => new(true, json, null);

    /// <summary>Builds a failed result. <paramref name="detail"/> is for server logs only.</summary>
    public static ProviderResult Fail(ProviderFailureKind failure, string? detail = null) =>
        new(false, null, failure, detail);
}

/// <summary>
/// Generates a fictional case. Implementations receive only the language and player count;
/// account data, player messages and credentials never enter the request body.
/// </summary>
public interface ICaseProvider
{
    /// <summary>Generates one case payload as raw JSON.</summary>
    Task<ProviderResult> GenerateAsync(CaseRequest request, CancellationToken cancellationToken);
}
