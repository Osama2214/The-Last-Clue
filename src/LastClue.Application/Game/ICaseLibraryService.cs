namespace LastClue.Application.GameState;

/// <summary>One case family in a bootstrap request.</summary>
public sealed record BootstrapFamily(string CaseKey, string Title, List<BootstrapVariant> Variants);

/// <summary>One reviewed variant in a bootstrap request.</summary>
public sealed record BootstrapVariant(int PlayerCount, string Language, string PayloadJson);

/// <summary>The complete bootstrap request: exactly five families with ten variants each.</summary>
public sealed record BootstrapRequest(List<BootstrapFamily> Families);

/// <summary>The summary returned after a successful bootstrap.</summary>
public sealed record BootstrapResult(int Families, int Variants);

/// <summary>Creates the first five reviewed fallback families atomically.</summary>
public interface ICaseLibraryService
{
    /// <summary>
    /// Requires an empty library, validates every variant and creates five published families
    /// in one transaction. Any invalid variant means nothing is created.
    /// </summary>
    Task<BootstrapResult> BootstrapAsync(
        BootstrapRequest request, string actorUserId, CancellationToken cancellationToken = default);
}
