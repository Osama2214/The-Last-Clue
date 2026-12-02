using System.Text.Json;
using LastClue.Application.Admin;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

/// <summary>
/// P2-T4-01, P2-T4-06, P2-T4-07 and P2-T4-10 (T10) — audit rows, blocking, the public game
/// monitor and the case library publish/retire rules against SQL Server.
/// </summary>
public sealed class AdminSqlTests(SqlServerRepositoryFixture fixture) : IClassFixture<SqlServerRepositoryFixture>
{
    [SqlServerFact]
    public async Task Case_versions_publish_only_when_validated_and_reviewed_and_five_families_always_stay()
    {
        var admin = await EnsureLibraryAsync();
        await using var scope = fixture.CreateScope();
        var cases = scope.ServiceProvider.GetRequiredService<ICaseLibraryService>();
        var library = await cases.GetLibraryAsync();
        var family = library.Families.Single(item => item.CaseKey == "family-0");
        var published = family.Versions.Single(version => version.Status == "Published");

        // Retiring one of exactly five complete families is refused.
        Assert.Equal(5, library.CompletePublishedFamilies);
        await Assert.ThrowsAsync<ConflictException>(() => cases.RetireAsync(admin, published.VersionId));

        var draft = await cases.CreateVersionAsync(admin, family.TemplateId, new CreateCaseVersionRequest(FullVariants()));
        Assert.Equal("Draft", draft.Status);
        Assert.All(draft.Coverage, cell => Assert.Equal(CaseCoverageStates.Unchecked, cell.State));

        // Neither an unreviewed nor an unvalidated version can be published.
        await Assert.ThrowsAsync<ConflictException>(() => cases.PublishAsync(admin, draft.VersionId));
        await Assert.ThrowsAsync<ValidationException>(() =>
            cases.ReviewAsync(admin, draft.VersionId, new CaseReviewRequest(true, true, false, true)));
        await cases.ReviewAsync(admin, draft.VersionId, new CaseReviewRequest(true, true, true, true));
        await Assert.ThrowsAsync<ConflictException>(() => cases.PublishAsync(admin, draft.VersionId));

        var report = await cases.ValidateAsync(admin, draft.VersionId);
        Assert.True(report.IsValid);
        Assert.Equal(10, report.Coverage.Count);

        var running = await AddRunningGameAsync(published.VersionId);
        var newer = await cases.PublishAsync(admin, draft.VersionId);
        Assert.Equal("Published", newer.Status);

        var after = (await cases.GetLibraryAsync()).Families.Single(item => item.CaseKey == "family-0");
        Assert.Equal("Retired", after.Versions.Single(version => version.VersionId == published.VersionId).Status);
        Assert.Equal(5, (await cases.GetLibraryAsync()).CompletePublishedFamilies);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var snapshot = await db.GameCases.AsNoTracking().SingleAsync(gameCase => gameCase.GameId == running.GameId);
        Assert.Equal(running.PayloadJson, snapshot.PayloadJson);
    }

    [SqlServerFact]
    public async Task Validation_reports_invalid_and_missing_cells()
    {
        var admin = await EnsureLibraryAsync();
        await using var scope = fixture.CreateScope();
        var cases = scope.ServiceProvider.GetRequiredService<ICaseLibraryService>();
        var family = await cases.CreateFamilyAsync(admin, new CreateCaseFamilyRequest("broken-" + Guid.NewGuid().ToString("N")[..6], "Broken"));
        var variants = FullVariants();
        variants.RemoveAt(variants.Count - 1);
        variants[0] = variants[0] with { PayloadJson = "{\"language\":\"en\"}" };

        var draft = await cases.CreateVersionAsync(admin, family.TemplateId, new CreateCaseVersionRequest(variants));
        var report = await cases.ValidateAsync(admin, draft.VersionId);

        Assert.False(report.IsValid);
        Assert.Contains(report.Coverage, cell => cell.State == CaseCoverageStates.Invalid);
        Assert.Contains(report.Coverage, cell => cell.State == CaseCoverageStates.Missing);
        Assert.NotEmpty(report.VariantIssues);
        await Assert.ThrowsAsync<DuplicateException>(() =>
            cases.CreateFamilyAsync(admin, new CreateCaseFamilyRequest(family.CaseKey, "Again")));
    }

    [SqlServerFact]
    public async Task Blocking_keeps_the_account_changes_its_stamp_and_is_audited()
    {
        var admin = await NewUserAsync("block-admin");
        var target = await NewUserAsync("block-target");
        string stamp;
        await using (var scope = fixture.CreateScope())
        {
            stamp = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
                .SingleAsync(user => user.Id == target)).SecurityStamp ?? string.Empty;
            var users = scope.ServiceProvider.GetRequiredService<IAdminUserService>();
            await Assert.ThrowsAsync<ValidationException>(() => users.SetBlockedAsync(admin, admin, true));
            Assert.True((await users.SetBlockedAsync(admin, target, true)).IsBlocked);
            await Assert.ThrowsAsync<NotFoundException>(() => users.SetBlockedAsync(admin, "missing", true));
        }

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == target);
            Assert.True(user.IsBlocked);
            Assert.NotEqual(stamp, user.SecurityStamp);
            var audit = await db.AdminAudit.AsNoTracking().SingleAsync(entry => entry.EntityId == target);
            Assert.Equal("user-block", audit.Action);
            Assert.Equal("{\"blocked\":true}", audit.SafeDetailsJson);
        }
    }

    [SqlServerFact]
    public async Task The_game_monitor_shows_public_status_only()
    {
        var game = await GameTestSeed.CreateAsync(fixture);
        await using var scope = fixture.CreateScope();
        var monitor = scope.ServiceProvider.GetRequiredService<IAdminGameMonitor>();

        var page = await monitor.ListAsync("active", 1, 50);
        var row = Assert.Single(page.Items, item => item.GameId == game.GameId);
        Assert.Equal(6, row.PlayerCount);
        Assert.Equal(2, row.DetectiveCount);

        var json = JsonSerializer.Serialize(page);
        Assert.DoesNotContain(game.CriminalId, json);
        Assert.DoesNotContain("archivist", json);
        Assert.DoesNotContain("script", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hinge pin", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("key seal", json, StringComparison.OrdinalIgnoreCase);
        await Assert.ThrowsAsync<ValidationException>(() => monitor.ListAsync("paused", 1, 50));
    }

    [SqlServerFact]
    public async Task Audit_rows_never_hold_case_text_scripts_or_solutions()
    {
        await EnsureLibraryAsync();
        await using var scope = fixture.CreateScope();
        var page = await scope.ServiceProvider.GetRequiredService<IAuditService>().GetAsync(1, 50);

        Assert.NotEmpty(page.Items);
        foreach (var entry in page.Items)
        {
            Assert.DoesNotContain("Script", entry.SafeDetailsJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Solution", entry.SafeDetailsJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Briefing", entry.SafeDetailsJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("password", entry.SafeDetailsJson, StringComparison.OrdinalIgnoreCase);
            using var _ = JsonDocument.Parse(entry.SafeDetailsJson);
        }
    }

    private static List<BootstrapVariant> FullVariants() =>
        CaseLibraryServiceTests.ValidRequest().Families[0].Variants;

    private async Task<string> EnsureLibraryAsync()
    {
        var admin = await NewUserAsync("case-admin");
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.CaseTemplates.AnyAsync())
        {
            await scope.ServiceProvider.GetRequiredService<ICaseLibraryService>()
                .BootstrapAsync(CaseLibraryServiceTests.ValidRequest(), admin);
        }

        return admin;
    }

    private async Task<string> NewUserAsync(string name)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = GameTestSeed.NewUser(name, fixture.Clock.UtcNow);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    /// <summary>A running game whose snapshot came from a variant of the given version.</summary>
    private async Task<(Guid GameId, string PayloadJson)> AddRunningGameAsync(Guid versionId)
    {
        var seeded = await GameTestSeed.CreateAsync(fixture);
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var variant = await db.CaseVariants.AsNoTracking().FirstAsync(item => item.CaseVersionId == versionId);
        var gameCase = await db.GameCases.SingleAsync(item => item.GameId == seeded.GameId);
        gameCase.CaseVariantId = variant.Id;
        gameCase.Source = CaseSource.Fallback;
        gameCase.PayloadJson = variant.PayloadJson;
        await db.SaveChangesAsync();
        return (seeded.GameId, variant.PayloadJson);
    }
}
