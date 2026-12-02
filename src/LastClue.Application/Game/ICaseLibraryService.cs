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

    /// <summary>Every family with its versions, status and 5 x 2 coverage.</summary>
    Task<CaseLibraryDto> GetLibraryAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates an empty, inactive family that versions can be added to.</summary>
    Task<CaseFamilyDto> CreateFamilyAsync(
        string actorUserId, CreateCaseFamilyRequest request, CancellationToken cancellationToken = default);

    /// <summary>Creates a Draft version with 0-10 not-yet-validated variants.</summary>
    Task<CaseVersionDto> CreateVersionAsync(
        string actorUserId, Guid templateId, CreateCaseVersionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Runs the case validator on every variant and reports the 5 x 2 coverage.</summary>
    Task<CaseValidationDto> ValidateAsync(
        string actorUserId, Guid versionId, CancellationToken cancellationToken = default);

    /// <summary>Records the human review checklist. It is separate from validation.</summary>
    Task<CaseVersionDto> ReviewAsync(
        string actorUserId, Guid versionId, CaseReviewRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes a reviewed version with exactly ten validated variants and retires the
    /// family's previous published version. Running games keep their snapshot.
    /// </summary>
    Task<CaseVersionDto> PublishAsync(
        string actorUserId, Guid versionId, CancellationToken cancellationToken = default);

    /// <summary>Retires a version. A published one only while five complete families remain.</summary>
    Task<CaseVersionDto> RetireAsync(
        string actorUserId, Guid versionId, CancellationToken cancellationToken = default);
}

public static class CaseCoverageStates
{
    public const string Missing = "missing";
    public const string Unchecked = "unchecked";
    public const string Valid = "valid";
    public const string Invalid = "invalid";
}

public sealed record CaseCoverageCell(int PlayerCount, string Language, string State);

public sealed record CaseVersionDto(
    Guid VersionId,
    Guid TemplateId,
    int VersionNo,
    string Status,
    string? ReviewedBy,
    DateTime? ReviewedAt,
    int VariantCount,
    int ValidatedCount,
    IReadOnlyList<CaseCoverageCell> Coverage);

public sealed record CaseFamilyDto(
    Guid TemplateId,
    string CaseKey,
    string Title,
    bool IsActive,
    IReadOnlyList<CaseVersionDto> Versions);

public sealed record CaseLibraryDto(int CompletePublishedFamilies, IReadOnlyList<CaseFamilyDto> Families);

public sealed record CreateCaseFamilyRequest(string CaseKey, string Title);

public sealed record CreateCaseVersionRequest(List<BootstrapVariant>? Variants);

/// <summary>The human checklist. Every item must be confirmed for the review to count.</summary>
public sealed record CaseReviewRequest(
    bool StoryIsFairAndSolvable,
    bool LanguagesTellTheSameCase,
    bool NoHarmfulContent,
    bool CluesMatchTheSolution);

public sealed record CaseVariantIssues(int PlayerCount, string Language, IReadOnlyList<string> Codes);

public sealed record CaseValidationDto(
    Guid VersionId,
    bool IsValid,
    IReadOnlyList<CaseCoverageCell> Coverage,
    IReadOnlyList<CaseVariantIssues> VariantIssues,
    IReadOnlyList<string> FamilyIssues);
