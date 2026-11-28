using LastClue.Application.Cases;
using LastClue.Application.Interfaces;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Picks randomly among published validated variants. The room's most recently completed
/// family is skipped when at least one alternative exists; if every candidate repeats, a
/// repeat is allowed so play can continue.
/// </summary>
internal sealed class FallbackCaseSelector(ICaseRepository cases, IRandom random) : IFallbackCaseSelector
{
    public async Task<FallbackSelection> SelectAsync(
        Guid roomId, string language, int playerCount, CancellationToken cancellationToken = default)
    {
        if (!CaseRules.IsSupportedLanguage(language) || !CaseRules.IsSupportedPlayerCount(playerCount))
            return FallbackSelection.NoValidCase();

        IReadOnlyList<CaseCandidate> candidates =
            await cases.GetPublishedCaseVariantsAsync(language, playerCount, cancellationToken);

        if (candidates.Count == 0)
            return FallbackSelection.NoValidCase();

        var lastFamily = await cases.GetLastCompletedCaseFamilyAsync(roomId, cancellationToken);
        if (lastFamily is not null)
        {
            var alternatives = candidates
                .Where(candidate => !string.Equals(candidate.FamilyKey, lastFamily, StringComparison.Ordinal))
                .ToArray();
            if (alternatives.Length > 0)
                candidates = alternatives;
        }

        var index = random.NextInt(candidates.Count);
        return FallbackSelection.From(candidates[index]);
    }
}
