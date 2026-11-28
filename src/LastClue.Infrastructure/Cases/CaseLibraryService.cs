using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Creates the first five reviewed fallback families in one transaction. Every variant is
/// validated before anything is written, so a single bad file leaves the library empty.
/// </summary>
internal sealed class CaseLibraryService(
    ICaseRepository cases,
    IUnitOfWork unitOfWork,
    IAdminRepository admin,
    CaseValidator validator,
    TimeProvider clock) : ICaseLibraryService
{
    private const int RequiredFamilies = 5;
    private const int RequiredVariantsPerFamily = 10;

    public async Task<BootstrapResult> BootstrapAsync(
        BootstrapRequest request, string actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);
        if (request.Families is null)
            throw new ValidationException("The families collection is required.");

        if (request.Families.Count != RequiredFamilies)
        {
            throw new ValidationException(
                $"Bootstrap requires exactly {RequiredFamilies} case families.");
        }

        var validated = ValidateRequest(request);
        if (!await cases.IsLibraryEmptyAsync(cancellationToken))
            throw new DuplicateException();

        var now = clock.GetUtcNow().UtcDateTime;
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var variantCount = 0;
            foreach (var family in validated)
            {
                var template = new CaseTemplate
                {
                    Id = Guid.NewGuid(),
                    CaseKey = family.CaseKey,
                    Title = family.Title,
                    IsActive = true
                };
                var version = new CaseVersion
                {
                    Id = Guid.NewGuid(),
                    TemplateId = template.Id,
                    VersionNo = 1,
                    ReviewStatus = ReviewStatus.Published,
                    ReviewedBy = actorUserId,
                    ReviewedAt = now
                };
                cases.AddCaseTemplate(template);
                cases.AddCaseVersion(version);

                foreach (var variant in family.Variants)
                {
                    cases.AddCaseVariants(
                    [
                        new CaseVariant
                        {
                            Id = Guid.NewGuid(),
                            CaseVersionId = version.Id,
                            PlayerCount = (byte)variant.Variant.PlayerCount,
                            Language = variant.Variant.Language,
                            PayloadJson = variant.Variant.PayloadJson,
                            IsValidated = true
                        }
                    ]);
                    variantCount++;
                }
            }

            admin.AddAuditEntry(new AdminAudit
            {
                Id = Guid.NewGuid(),
                ActorId = actorUserId,
                Action = "case-library-bootstrap",
                EntityType = "CaseLibrary",
                EntityId = "bootstrap",
                OccurredAt = now,
                SafeDetailsJson = JsonSerializer.Serialize(new
                {
                    families = validated.Count,
                    variants = variantCount
                })
            });

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new BootstrapResult(validated.Count, variantCount);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private List<ValidatedFamily> ValidateRequest(BootstrapRequest request)
    {
        var caseKeys = new HashSet<string>(StringComparer.Ordinal);
        var validated = new List<ValidatedFamily>(request.Families.Count);

        foreach (var family in request.Families)
        {
            if (family is null || family.Variants is null
                || string.IsNullOrWhiteSpace(family.CaseKey) || string.IsNullOrWhiteSpace(family.Title))
                throw new ValidationException("Each case family needs a case key, a title and its variants.");

            if (!caseKeys.Add(family.CaseKey))
                throw new ValidationException("Case family keys must be unique.");

            if (family.Variants.Count != RequiredVariantsPerFamily)
                throw new ValidationException(
                    $"Family '{family.CaseKey}' must contain exactly {RequiredVariantsPerFamily} variants.");

            var parsed = new List<(BootstrapVariant Variant, CasePayload Payload)>();
            var coverage = new HashSet<(int PlayerCount, string Language)>();

            foreach (var variant in family.Variants)
            {
                if (variant is null || string.IsNullOrWhiteSpace(variant.PayloadJson))
                    throw new ValidationException($"Family '{family.CaseKey}' contains an empty variant.");

                var report = validator.Validate(variant.PayloadJson, variant.Language, variant.PlayerCount);
                if (!report.IsValid)
                {
                    var codes = string.Join(", ", report.Issues.Select(issue => issue.Code).Distinct());
                    throw new ValidationException(
                        $"Variant {family.CaseKey}/{variant.PlayerCount}-{variant.Language} failed validation: {codes}.");
                }

                var payload = CasePayloadParser.Parse(variant.PayloadJson)
                    ?? throw new ValidationException(
                        $"Variant {family.CaseKey}/{variant.PlayerCount}-{variant.Language} could not be parsed.");

                if (!coverage.Add((variant.PlayerCount, variant.Language)))
                {
                    throw new ValidationException(
                        $"Family '{family.CaseKey}' has more than one variant for {variant.PlayerCount}-{variant.Language}.");
                }

                parsed.Add((variant, payload));
            }

            var expectedCoverage = CaseRules.SuspectCounts.Keys
                .SelectMany(count => new[] { (count, "en"), (count, "ar") })
                .ToHashSet();
            if (!coverage.SetEquals(expectedCoverage))
            {
                throw new ValidationException(
                    $"Family '{family.CaseKey}' must cover 4-8 players in English and Arabic.");
            }

            ValidateFamilyConsistency(family.CaseKey, parsed);
            validated.Add(new ValidatedFamily(family.CaseKey, family.Title, parsed));
        }

        return validated;
    }

    private static void ValidateFamilyConsistency(
        string caseKey, List<(BootstrapVariant Variant, CasePayload Payload)> variants)
    {
        var criminalKeys = variants.Select(item => item.Payload.CriminalKey).Distinct(StringComparer.Ordinal).ToArray();
        if (criminalKeys.Length != 1)
        {
            throw new ValidationException(
                $"Family '{caseKey}' must use the same criminal character in every variant.");
        }

        foreach (var group in variants.GroupBy(item => item.Payload.PlayerCount))
        {
            var characterSets = group.Select(item =>
                item.Payload.Characters.Select(character => character.Key).ToHashSet(StringComparer.Ordinal)).ToArray();
            var clueSets = group.Select(item =>
                item.Payload.Clues.Select(clue => clue.Key).ToHashSet(StringComparer.Ordinal)).ToArray();

            if (characterSets.Any(set => !set.SetEquals(characterSets[0])))
            {
                throw new ValidationException(
                    $"Family '{caseKey}' must use identical character keys for the same player count.");
            }

            if (clueSets.Any(set => !set.SetEquals(clueSets[0])))
            {
                throw new ValidationException(
                    $"Family '{caseKey}' must use identical clue keys for the same player count.");
            }
        }

        var ordered = variants
            .GroupBy(item => item.Payload.PlayerCount)
            .OrderBy(group => group.Key)
            .Select(group => group.First().Payload)
            .ToArray();

        for (var index = 1; index < ordered.Length; index++)
        {
            var smaller = ordered[index - 1];
            var larger = ordered[index];

            var missingCharacters = smaller.Characters
                .Select(character => character.Key)
                .Except(larger.Characters.Select(character => character.Key), StringComparer.Ordinal)
                .ToArray();
            if (missingCharacters.Length > 0)
            {
                throw new ValidationException(
                    $"Family '{caseKey}' removes characters that the larger variant still needs: {string.Join(", ", missingCharacters)}.");
            }

            var missingClues = smaller.Clues
                .Select(clue => clue.Key)
                .Except(larger.Clues.Select(clue => clue.Key), StringComparer.Ordinal)
                .ToArray();
            if (missingClues.Length > 0)
            {
                throw new ValidationException(
                    $"Family '{caseKey}' uses clue keys that the larger variant does not have: {string.Join(", ", missingClues)}.");
            }
        }
    }

    private sealed record ValidatedFamily(
        string CaseKey,
        string Title,
        List<(BootstrapVariant Variant, CasePayload Payload)> Variants);
}
