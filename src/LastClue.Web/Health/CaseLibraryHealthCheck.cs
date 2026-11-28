using LastClue.Application.Domain;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace LastClue.Web.Health;

/// <summary>
/// Readiness requires at least five active families whose published version has ten
/// validated variants (five player counts in both languages).
/// </summary>
internal sealed class CaseLibraryHealthCheck(AppDbContext database) : IHealthCheck
{
    public const int RequiredFamilies = 5;
    public const int RequiredVariants = 10;

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var counts = await (
            from variant in database.CaseVariants.AsNoTracking()
            join version in database.CaseVersions.AsNoTracking() on variant.CaseVersionId equals version.Id
            join template in database.CaseTemplates.AsNoTracking() on version.TemplateId equals template.Id
            where template.IsActive && version.ReviewStatus == ReviewStatus.Published && variant.IsValidated
            group variant by version.Id into versions
            select versions.Count()
        ).ToListAsync(cancellationToken);

        var complete = counts.Count(count => count == RequiredVariants);
        return complete >= RequiredFamilies
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy(
                $"The case library holds {complete} complete reviewed families; {RequiredFamilies} are required.");
    }
}
