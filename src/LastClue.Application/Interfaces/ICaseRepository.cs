using LastClue.Application.Cases;
using LastClue.Application.Domain;

namespace LastClue.Application.Interfaces;

/// <summary>Persists case families, versions, variants and the case snapshot a game is played with.</summary>
public interface ICaseRepository
{
    /// <summary>Loads validated variants from active templates and published versions for internal game startup.</summary>
    Task<IReadOnlyList<CaseCandidate>> GetPublishedCaseVariantsAsync(
        string language, int playerCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the case family key of the room's most recently completed game, or null when
    /// the room has no completed game or the game used an AI snapshot.
    /// </summary>
    Task<string?> GetLastCompletedCaseFamilyAsync(Guid roomId, CancellationToken cancellationToken = default);

    /// <summary>Counts active families whose published version has ten validated variants.</summary>
    Task<int> CountCompletePublishedFamiliesAsync(CancellationToken cancellationToken = default);

    /// <summary>True when the case library has no families at all.</summary>
    Task<bool> IsLibraryEmptyAsync(CancellationToken cancellationToken = default);

    /// <summary>Tracks a new case family for insertion.</summary>
    void AddCaseTemplate(CaseTemplate template);

    /// <summary>Tracks a new case version for insertion.</summary>
    void AddCaseVersion(CaseVersion version);

    /// <summary>Tracks new case variants for insertion.</summary>
    void AddCaseVariants(IEnumerable<CaseVariant> variants);

    /// <summary>Tracks the selected case snapshot for insertion.</summary>
    void AddGameCase(GameCase gameCase);
}
