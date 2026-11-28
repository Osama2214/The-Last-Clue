using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Infrastructure.Repositories;

internal sealed class CaseRepository(AppDbContext database) : ICaseRepository
{
    public async Task<IReadOnlyList<CaseCandidate>> GetPublishedCaseVariantsAsync(
        string language, int playerCount, CancellationToken cancellationToken)
    {
        var query =
            from variant in database.CaseVariants
            join version in database.CaseVersions on variant.CaseVersionId equals version.Id
            join template in database.CaseTemplates on version.TemplateId equals template.Id
            where template.IsActive && version.ReviewStatus == ReviewStatus.Published
                && variant.IsValidated && variant.Language == language && variant.PlayerCount == playerCount
            orderby template.CaseKey
            select new CaseCandidate(
                variant.Id, template.CaseKey, variant.Language, variant.PlayerCount, variant.PayloadJson);

        return await query.AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task<string?> GetLastCompletedCaseFamilyAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var variantId = await database.Games
            .Where(game => game.RoomId == roomId && game.Status == GameStatus.Completed)
            .OrderByDescending(game => game.CompletedAt)
            .ThenByDescending(game => game.CreatedAt)
            .Select(game => database.GameCases
                .Where(gameCase => gameCase.GameId == game.Id && gameCase.CaseVariantId != null)
                .Select(gameCase => gameCase.CaseVariantId!.Value)
                .FirstOrDefault())
            .FirstOrDefaultAsync(cancellationToken);

        if (variantId == Guid.Empty)
            return null;

        var query =
            from variant in database.CaseVariants
            join version in database.CaseVersions on variant.CaseVersionId equals version.Id
            join template in database.CaseTemplates on version.TemplateId equals template.Id
            where variant.Id == variantId
            select template.CaseKey;

        return await query.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<int> CountCompletePublishedFamiliesAsync(CancellationToken cancellationToken)
    {
        var counts = await (
            from variant in database.CaseVariants
            join version in database.CaseVersions on variant.CaseVersionId equals version.Id
            join template in database.CaseTemplates on version.TemplateId equals template.Id
            where template.IsActive && version.ReviewStatus == ReviewStatus.Published && variant.IsValidated
            group variant by version.Id into versions
            select versions.Count()
        ).ToListAsync(cancellationToken);

        return counts.Count(count => count == 10);
    }

    public async Task<bool> IsLibraryEmptyAsync(CancellationToken cancellationToken) =>
        !await database.CaseTemplates.AnyAsync(cancellationToken);

    public void AddCaseTemplate(CaseTemplate template) => database.CaseTemplates.Add(template);

    public void AddCaseVersion(CaseVersion version) => database.CaseVersions.Add(version);

    public void AddCaseVariants(IEnumerable<CaseVariant> variants) => database.CaseVariants.AddRange(variants);

    public void AddGameCase(GameCase gameCase) => database.GameCases.Add(gameCase);
}
