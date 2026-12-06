using LastClue.Application.Admin;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Manages the fallback case library. The bootstrap creates the first five reviewed families in
/// one transaction; later versions go Draft, validated, reviewed and published one at a time.
/// Every change is audited, and games keep the case snapshot they started with.
/// </summary>
internal sealed class CaseLibraryService(
    ICaseRepository cases,
    IUnitOfWork unitOfWork,
    IAuditService audit,
    AppDbContext database,
    CaseValidator validator,
    CaseConsistencyChecker consistency,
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

            audit.Write(actorUserId, "case-library-bootstrap", "CaseLibrary", "bootstrap",
                AuditDetails.Empty.With("families", validated.Count).With("variants", variantCount));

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

    public async Task<CaseLibraryDto> GetLibraryAsync(CancellationToken cancellationToken = default)
    {
        var templates = await database.CaseTemplates.AsNoTracking()
            .OrderBy(template => template.CaseKey).ToListAsync(cancellationToken);
        var versions = await database.CaseVersions.AsNoTracking().ToListAsync(cancellationToken);
        var variants = await database.CaseVariants.AsNoTracking()
            .Select(variant => new { variant.CaseVersionId, variant.PlayerCount, variant.Language, variant.IsValidated })
            .ToListAsync(cancellationToken);
        var byVersion = variants.ToLookup(variant => variant.CaseVersionId);

        var families = templates.Select(template => new CaseFamilyDto(
            template.Id,
            template.CaseKey,
            template.Title,
            template.IsActive,
            versions.Where(version => version.TemplateId == template.Id)
                .OrderByDescending(version => version.VersionNo)
                .Select(version => ToDto(version, byVersion[version.Id]
                    .Select(variant => (variant.PlayerCount, variant.Language, variant.IsValidated))))
                .ToArray())).ToArray();

        return new CaseLibraryDto(await cases.CountCompletePublishedFamiliesAsync(cancellationToken), families);
    }

    public async Task<CaseFamilyDto> CreateFamilyAsync(
        string actorUserId, CreateCaseFamilyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caseKey = request.CaseKey?.Trim() ?? string.Empty;
        var title = request.Title?.Trim() ?? string.Empty;
        if (!System.Text.RegularExpressions.Regex.IsMatch(caseKey, "^[a-z0-9][a-z0-9-]{1,48}$"))
            throw new ValidationException("The case key must be 2-49 lowercase letters, digits or dashes.",
                new Dictionary<string, string> { ["caseKey"] = "Use 2-49 lowercase letters, digits or dashes." });
        if (title.Length is < 1 or > 120)
            throw new ValidationException("The title must be 1-120 characters.",
                new Dictionary<string, string> { ["title"] = "Enter a title of 1-120 characters." });
        if (await database.CaseTemplates.AnyAsync(template => template.CaseKey == caseKey, cancellationToken))
            throw new DuplicateException();

        var template = new CaseTemplate { Id = Guid.NewGuid(), CaseKey = caseKey, Title = title, IsActive = true };
        cases.AddCaseTemplate(template);
        audit.Write(actorUserId, "case-family-create", "CaseTemplate", template.Id.ToString(),
            AuditDetails.Empty.With("caseKey", caseKey));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new CaseFamilyDto(template.Id, template.CaseKey, template.Title, template.IsActive, []);
    }

    public async Task<CaseVersionDto> CreateVersionAsync(
        string actorUserId, Guid templateId, CreateCaseVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var variants = request.Variants ?? [];
        if (variants.Count > RequiredVariantsPerFamily)
            throw new ValidationException($"A version holds at most {RequiredVariantsPerFamily} variants.");

        var seen = new HashSet<(int, string)>();
        foreach (var variant in variants)
        {
            if (variant is null || !CaseRules.SuspectCounts.ContainsKey(variant.PlayerCount)
                || !CaseRules.Languages.Contains(variant.Language ?? string.Empty))
                throw new ValidationException("Each variant needs a player count of 4-8 and a language of en or ar.");
            if (string.IsNullOrWhiteSpace(variant.PayloadJson))
                throw new ValidationException("Each variant needs its case JSON.");
            if (!seen.Add((variant.PlayerCount, variant.Language!)))
                throw new ValidationException($"There is more than one {variant.PlayerCount}-{variant.Language} variant.");
        }

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await LockLibraryAsync(cancellationToken);
            if (!await database.CaseTemplates.AnyAsync(template => template.Id == templateId, cancellationToken))
                throw new NotFoundException();

            var versionNo = (await database.CaseVersions
                .Where(version => version.TemplateId == templateId)
                .MaxAsync(version => (int?)version.VersionNo, cancellationToken) ?? 0) + 1;
            var version = new CaseVersion
            {
                Id = Guid.NewGuid(),
                TemplateId = templateId,
                VersionNo = versionNo,
                ReviewStatus = ReviewStatus.Draft
            };
            cases.AddCaseVersion(version);
            var rows = variants.Select(variant => new CaseVariant
            {
                Id = Guid.NewGuid(),
                CaseVersionId = version.Id,
                PlayerCount = (byte)variant.PlayerCount,
                Language = variant.Language,
                PayloadJson = variant.PayloadJson,
                IsValidated = false
            }).ToArray();
            cases.AddCaseVariants(rows);
            audit.Write(actorUserId, "case-version-create", "CaseVersion", version.Id.ToString(),
                AuditDetails.Empty.With("templateId", templateId).With("versionNo", versionNo).With("variants", rows.Length));

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return ToDto(version, rows.Select(row => (row.PlayerCount, row.Language, row.IsValidated)));
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<CaseValidationDto> ValidateAsync(
        string actorUserId, Guid versionId, CancellationToken cancellationToken = default)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await LockLibraryAsync(cancellationToken);
            var version = await LoadVersionAsync(versionId, cancellationToken);
            if (version.ReviewStatus is not (ReviewStatus.Draft or ReviewStatus.Reviewed))
                throw new ConflictException(DomainErrorCode.NotAvailable, detail: "Only draft or reviewed versions can be validated.");

            var variants = await database.CaseVariants
                .Where(variant => variant.CaseVersionId == versionId).ToListAsync(cancellationToken);
            var variantIssues = new List<CaseVariantIssues>();
            var parsed = new List<(BootstrapVariant Variant, CasePayload Payload)>();

            foreach (var variant in variants.OrderBy(item => item.PlayerCount).ThenBy(item => item.Language, StringComparer.Ordinal))
            {
                var report = validator.Validate(variant.PayloadJson, variant.Language, variant.PlayerCount);
                var payload = report.IsValid ? CasePayloadParser.Parse(variant.PayloadJson) : null;
                // A well-formed case can still be broken as a story (unsolvable, wrong language...).
                var storyErrors = payload is null ? [] : consistency.Check(payload).Errors.Select(issue => issue.Code).ToArray();
                if (storyErrors.Length > 0)
                {
                    variant.IsValidated = false;
                    variantIssues.Add(new CaseVariantIssues(variant.PlayerCount, variant.Language,
                        storyErrors.Distinct(StringComparer.Ordinal).ToArray()));
                    continue;
                }

                variant.IsValidated = payload is not null;
                if (payload is null)
                {
                    var codes = report.Issues.Select(issue => issue.Code).Distinct(StringComparer.Ordinal).ToArray();
                    variantIssues.Add(new CaseVariantIssues(variant.PlayerCount, variant.Language,
                        codes.Length == 0 ? ["unparseable"] : codes));
                    continue;
                }

                parsed.Add((new BootstrapVariant(variant.PlayerCount, variant.Language, variant.PayloadJson), payload));
            }

            var familyIssues = new List<string>();
            var template = await database.CaseTemplates.AsNoTracking()
                .SingleAsync(item => item.Id == version.TemplateId, cancellationToken);
            if (parsed.Count > 0)
            {
                try
                {
                    ValidateFamilyConsistency(template.CaseKey, parsed);
                }
                catch (ValidationException exception)
                {
                    familyIssues.Add(exception.Message);
                }
            }

            if (familyIssues.Count > 0)
            {
                // A family that does not hang together cannot be published, even when each
                // variant passes on its own.
                foreach (var variant in variants)
                    variant.IsValidated = false;
            }

            var coverage = Coverage(variants.Select(variant => (variant.PlayerCount, variant.Language, variant.IsValidated)),
                invalid: variantIssues.Select(issue => (issue.PlayerCount, issue.Language)).ToHashSet());
            var isValid = familyIssues.Count == 0 && variantIssues.Count == 0
                && coverage.All(cell => cell.State == CaseCoverageStates.Valid);

            audit.Write(actorUserId, "case-version-validate", "CaseVersion", versionId.ToString(),
                AuditDetails.Empty.With("versionNo", version.VersionNo)
                    .With("validatedVariants", variants.Count(variant => variant.IsValidated))
                    .With("issues", variantIssues.Count + familyIssues.Count));

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new CaseValidationDto(versionId, isValid, coverage, variantIssues, familyIssues);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<CaseVersionDto> ReviewAsync(
        string actorUserId, Guid versionId, CaseReviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!(request.StoryIsFairAndSolvable && request.LanguagesTellTheSameCase
            && request.NoHarmfulContent && request.CluesMatchTheSolution))
            throw new ValidationException("Every review checklist item must be confirmed.");

        return await ChangeStatusAsync(actorUserId, versionId, "case-version-review", async (version, now) =>
        {
            if (version.ReviewStatus != ReviewStatus.Draft)
                throw new ConflictException(DomainErrorCode.NotAvailable, detail: "Only a draft version can be reviewed.");
            version.ReviewStatus = ReviewStatus.Reviewed;
            version.ReviewedBy = actorUserId;
            version.ReviewedAt = now;
            await Task.CompletedTask;
        }, cancellationToken);
    }

    public Task<CaseVersionDto> PublishAsync(
        string actorUserId, Guid versionId, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(actorUserId, versionId, "case-version-publish", async (version, _) =>
        {
            if (version.ReviewStatus != ReviewStatus.Reviewed)
                throw new ConflictException(DomainErrorCode.NotAvailable, detail: "Only a reviewed version can be published.");

            var variants = await database.CaseVariants.AsNoTracking()
                .Where(variant => variant.CaseVersionId == version.Id)
                .Select(variant => new { variant.PlayerCount, variant.Language, variant.IsValidated })
                .ToListAsync(cancellationToken);
            var coverage = Coverage(variants.Select(variant => (variant.PlayerCount, variant.Language, variant.IsValidated)));
            if (variants.Count != RequiredVariantsPerFamily || coverage.Any(cell => cell.State != CaseCoverageStates.Valid))
            {
                throw new ConflictException(DomainErrorCode.NotAvailable,
                    detail: $"Publishing needs exactly {RequiredVariantsPerFamily} validated variants covering 4-8 players in English and Arabic.");
            }

            var previous = await database.CaseVersions
                .Where(item => item.TemplateId == version.TemplateId && item.ReviewStatus == ReviewStatus.Published)
                .ToListAsync(cancellationToken);
            foreach (var item in previous)
                item.ReviewStatus = ReviewStatus.Retired;
            // The filtered unique index allows one published version per family, so the old one
            // must be retired before the new one is published.
            await unitOfWork.SaveChangesAsync(cancellationToken);

            version.ReviewStatus = ReviewStatus.Published;
            var template = await database.CaseTemplates.SingleAsync(item => item.Id == version.TemplateId, cancellationToken);
            template.IsActive = true;
        }, cancellationToken);

    public Task<CaseVersionDto> RetireAsync(
        string actorUserId, Guid versionId, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(actorUserId, versionId, "case-version-retire", async (version, _) =>
        {
            if (version.ReviewStatus == ReviewStatus.Retired)
                throw new ConflictException(DomainErrorCode.NotAvailable, detail: "The version is already retired.");

            if (version.ReviewStatus == ReviewStatus.Published)
            {
                var complete = await cases.CountCompletePublishedFamiliesAsync(cancellationToken);
                var thisIsComplete = await database.CaseVariants
                    .CountAsync(variant => variant.CaseVersionId == version.Id && variant.IsValidated, cancellationToken)
                    == RequiredVariantsPerFamily;
                if (thisIsComplete && complete - 1 < RequiredFamilies)
                {
                    throw new ConflictException(DomainErrorCode.NotAvailable,
                        detail: $"At least {RequiredFamilies} complete families must stay published.");
                }
            }

            version.ReviewStatus = ReviewStatus.Retired;
        }, cancellationToken);

    private async Task<CaseVersionDto> ChangeStatusAsync(
        string actorUserId,
        Guid versionId,
        string action,
        Func<CaseVersion, DateTime, Task> change,
        CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await LockLibraryAsync(cancellationToken);
            var version = await LoadVersionAsync(versionId, cancellationToken);
            var previousStatus = version.ReviewStatus;
            await change(version, clock.GetUtcNow().UtcDateTime);

            audit.Write(actorUserId, action, "CaseVersion", versionId.ToString(),
                AuditDetails.Empty.With("versionNo", version.VersionNo)
                    .With("previousStatus", previousStatus.ToString())
                    .With("status", version.ReviewStatus.ToString()));

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);

            var variants = await database.CaseVariants.AsNoTracking()
                .Where(variant => variant.CaseVersionId == versionId)
                .Select(variant => new { variant.PlayerCount, variant.Language, variant.IsValidated })
                .ToListAsync(cancellationToken);
            return ToDto(version, variants.Select(variant => (variant.PlayerCount, variant.Language, variant.IsValidated)));
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Serializes every library change: concurrent publishes and retires would otherwise both
    /// see five complete families and could leave fewer.
    /// </summary>
    private Task LockLibraryAsync(CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlRawAsync(
            "SELECT COUNT(*) FROM [CaseTemplates] WITH (UPDLOCK, HOLDLOCK, TABLOCK)", cancellationToken);

    private async Task<CaseVersion> LoadVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
        await database.CaseVersions.SingleOrDefaultAsync(version => version.Id == versionId, cancellationToken)
        ?? throw new NotFoundException();

    private static CaseVersionDto ToDto(
        CaseVersion version, IEnumerable<(byte PlayerCount, string Language, bool IsValidated)> variants)
    {
        var list = variants.ToArray();
        return new CaseVersionDto(
            version.Id,
            version.TemplateId,
            version.VersionNo,
            version.ReviewStatus.ToString(),
            version.ReviewedBy,
            version.ReviewedAt,
            list.Length,
            list.Count(variant => variant.IsValidated),
            Coverage(list));
    }

    /// <summary>The 5 x 2 grid: one cell per player count (4-8) and language (en, ar).</summary>
    private static IReadOnlyList<CaseCoverageCell> Coverage(
        IEnumerable<(byte PlayerCount, string Language, bool IsValidated)> variants,
        IReadOnlySet<(int, string)>? invalid = null)
    {
        var present = variants.ToDictionary(variant => ((int)variant.PlayerCount, variant.Language), variant => variant.IsValidated);
        return CaseRules.SuspectCounts.Keys.Order()
            .SelectMany(count => new[] { "en", "ar" }.Select(language =>
            {
                var state = !present.TryGetValue((count, language), out var validated) ? CaseCoverageStates.Missing
                    : validated ? CaseCoverageStates.Valid
                    : invalid?.Contains((count, language)) == true ? CaseCoverageStates.Invalid
                    : CaseCoverageStates.Unchecked;
                return new CaseCoverageCell(count, language, state);
            }))
            .ToArray();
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
                var storyErrors = consistency.Check(payload).Errors.Select(issue => issue.Code).Distinct().ToArray();
                if (storyErrors.Length > 0)
                    throw new ValidationException(
                        $"Variant {family.CaseKey}/{variant.PlayerCount}-{variant.Language} failed the story check: {string.Join(", ", storyErrors)}.");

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
