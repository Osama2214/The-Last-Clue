using LastClue.Application.Admin;
using LastClue.Application.Progress;
using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Cases;

namespace LastClue.Infrastructure.Tests;

public sealed class CaseLibraryServiceTests
{
    [Fact]
    public async Task A_valid_request_creates_five_families_and_fifty_variants()
    {
        var repository = new FakeCaseRepository();
        var unitOfWork = new FakeUnitOfWork();
        var admin = new FakeAuditService();
        var service = new CaseLibraryService(repository, unitOfWork, admin, null!, new CaseValidator(), new CaseConsistencyChecker(), TimeProvider.System);

        var result = await service.BootstrapAsync(ValidRequest(), "admin-1");

        Assert.Equal(new BootstrapResult(5, 50), result);
        Assert.Equal(5, repository.Templates.Count);
        Assert.Equal(5, repository.Versions.Count);
        Assert.Equal(50, repository.Variants.Count);
        Assert.Single(admin.Audits);
        Assert.True(unitOfWork.Committed);
        Assert.All(repository.Versions, version => Assert.Equal(ReviewStatus.Published, version.ReviewStatus));
        Assert.All(repository.Variants, variant => Assert.True(variant.IsValidated));
    }

    [Fact]
    public async Task A_non_empty_library_is_rejected_before_any_write()
    {
        var repository = new FakeCaseRepository { LibraryEmpty = false };
        var unitOfWork = new FakeUnitOfWork();
        var service = new CaseLibraryService(repository, unitOfWork, new FakeAuditService(), null!, new CaseValidator(), new CaseConsistencyChecker(), TimeProvider.System);

        await Assert.ThrowsAsync<DuplicateException>(() =>
            service.BootstrapAsync(ValidRequest(), "admin-1"));

        Assert.Empty(repository.Templates);
        Assert.False(unitOfWork.Committed);
    }

    [Fact]
    public async Task An_invalid_variant_means_nothing_is_created()
    {
        var request = ValidRequest(family =>
        {
            var first = family.Variants[0];
            family.Variants[0] = first with { PayloadJson = "{}" };
        });
        var repository = new FakeCaseRepository();
        var unitOfWork = new FakeUnitOfWork();
        var service = new CaseLibraryService(repository, unitOfWork, new FakeAuditService(), null!, new CaseValidator(), new CaseConsistencyChecker(), TimeProvider.System);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.BootstrapAsync(request, "admin-1"));

        Assert.Empty(repository.Templates);
        Assert.Empty(repository.Variants);
        Assert.False(unitOfWork.Committed);
    }

    [Fact]
    public async Task An_incomplete_family_is_rejected()
    {
        var request = ValidRequest(family => family.Variants.RemoveAt(0));
        var service = new CaseLibraryService(
            new FakeCaseRepository(), new FakeUnitOfWork(), new FakeAuditService(), null!,
            new CaseValidator(), new CaseConsistencyChecker(), TimeProvider.System);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.BootstrapAsync(request, "admin-1"));
    }

    [Fact]
    public async Task Inconsistent_criminal_keys_are_rejected()
    {
        var request = ValidRequest(family =>
        {
            for (var index = 0; index < family.Variants.Count; index++)
            {
                var variant = family.Variants[index];
                family.Variants[index] = variant.PlayerCount == 4
                    ? variant with { PayloadJson = Payload(4, variant.Language, "criminal-a") }
                    : variant with { PayloadJson = Payload(variant.PlayerCount, variant.Language, "criminal-b") };
            }
        });
        var service = new CaseLibraryService(
            new FakeCaseRepository(), new FakeUnitOfWork(), new FakeAuditService(), null!,
            new CaseValidator(), new CaseConsistencyChecker(), TimeProvider.System);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.BootstrapAsync(request, "admin-1"));
    }

    internal static BootstrapRequest ValidRequest(Action<BootstrapFamily>? mutate = null)
    {
        var families = new List<BootstrapFamily>();
        for (var index = 0; index < 5; index++)
        {
            var variants = new List<BootstrapVariant>();
            for (var playerCount = 4; playerCount <= 8; playerCount++)
            {
                foreach (var language in new[] { "en", "ar" })
                    variants.Add(new BootstrapVariant(playerCount, language, Payload(playerCount, language)));
            }

            var family = new BootstrapFamily("family-" + index, "Family " + index, variants);
            mutate?.Invoke(family);
            families.Add(family);
        }

        return new BootstrapRequest(families);
    }

    private static readonly string[] Names = ["Adam", "Basma", "Celine", "Dina", "Emad", "Fady", "Gamal", "Hoda"];
    private static readonly string[] ArabicNames = ["آدم", "بسمة", "سيلين", "دينا", "عماد", "فادي", "جمال", "هدى"];
    private static readonly string[] ArabicRoles = ["الحارس", "الرسام", "الطباخ", "السواق", "البواب", "الجنايني", "الكاتب", "المدرس"];
    private static readonly string[] Roles = ["Keeper", "Painter", "Cook", "Driver", "Guard", "Gardener", "Clerk", "Tutor"];

    internal static string Payload(int playerCount, string language, string criminal = "criminal")
    {
        var ar = language == "ar";
        var names = ar ? ArabicNames : Names;
        var roles = ar ? ArabicRoles : Roles;
        var suspectCount = CaseRules.SuspectCount(playerCount);
        var characters = Enumerable.Range(1, suspectCount)
            .Select(index => new
            {
                key = index == 1 ? criminal : "suspect-" + index,
                name = names[index - 1] + (ar ? " حسن" : " Test"),
                roleDescription = roles[index - 1] + (ar ? " في البيت." : " of the house.")
            })
            .ToArray();
        var scripts = characters.ToDictionary(character => character.key, character => (ar ? "دي حكايتك يا " : "Script ") + character.key);
        var payload = new
        {
            language,
            playerCount,
            briefing = ar ? "حاجة مهمة اختفت من البيت." : "Briefing",
            characters,
            criminalKey = criminal,
            scripts,
            timeline = new[] { new { time = "08:00", @event = names[0] + (ar ? " بياخد الحاجة." : " takes the item.") } },
            solution = names[0] + (ar ? " خد الحاجة." : " took the item."),
            clues = new[]
            {
                new { key = "clue-1", round = 1, audience = "Public", body = ar ? "الباب كان مقفول." : "Body 1" },
                new { key = "clue-2", round = 2, audience = "Detectives", body = (ar ? "شاهد شاف " : "A witness saw ") + names[0] + (ar ? " جنب الصندوق." : " near the case.") },
                new { key = "clue-3", round = 3, audience = "Public", body = names[0] + (ar ? " كان معاه المفتاح الوحيد." : " had the only key.") }
            }
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private sealed class FakeCaseRepository : ICaseRepository
    {
        public bool LibraryEmpty { get; init; } = true;
        public List<CaseTemplate> Templates { get; } = [];
        public List<CaseVersion> Versions { get; } = [];
        public List<CaseVariant> Variants { get; } = [];

        public Task<IReadOnlyList<CaseCandidate>> GetPublishedCaseVariantsAsync(
            string language, int playerCount, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CaseCandidate>>([]);

        public Task<string?> GetLastCompletedCaseFamilyAsync(
            Guid roomId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<int> CountCompletePublishedFamiliesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(5);

        public Task<bool> IsLibraryEmptyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(LibraryEmpty);

        public void AddCaseTemplate(CaseTemplate template) => Templates.Add(template);
        public void AddCaseVersion(CaseVersion version) => Versions.Add(version);
        public void AddCaseVariants(IEnumerable<CaseVariant> variants) => Variants.AddRange(variants);
        public void AddGameCase(GameCase gameCase) => throw new NotSupportedException();
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public bool Committed { get; private set; }

        public Task BeginTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Committed = true;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeAuditService : IAuditService
    {
        public List<string> Audits { get; } = [];

        public void Write(string actorId, string action, string entityType, string entityId, AuditDetails details) =>
            Audits.Add(action + ":" + details.ToJson());

        public Task<PagedResult<AdminAuditDto>> GetAsync(int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
