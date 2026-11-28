using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Cases;

namespace LastClue.Infrastructure.Tests;

public sealed class FallbackCaseSelectorTests
{
    [Fact]
    public async Task No_candidates_returns_no_valid_case()
    {
        var selector = new FallbackCaseSelector(new FakeCaseRepository { Variants = [] }, new FixedRandom(0));

        var result = await selector.SelectAsync(Guid.NewGuid(), "en", 4);

        Assert.False(result.Found);
        Assert.Null(result.Variant);
    }

    [Fact]
    public async Task The_injected_random_index_selects_a_candidate()
    {
        var repository = new FakeCaseRepository
        {
            Variants =
            [
                Candidate("family-a", 4, "en"),
                Candidate("family-b", 4, "en")
            ]
        };
        var selector = new FallbackCaseSelector(repository, new FixedRandom(1));

        var result = await selector.SelectAsync(Guid.NewGuid(), "en", 4);

        Assert.True(result.Found);
        Assert.Equal("family-b", result.Variant!.FamilyKey);
    }

    [Fact]
    public async Task The_last_completed_family_is_avoided_when_an_alternative_exists()
    {
        var repository = new FakeCaseRepository
        {
            Variants =
            [
                Candidate("family-a", 4, "en"),
                Candidate("family-b", 4, "en")
            ],
            LastFamily = "family-a"
        };
        var selector = new FallbackCaseSelector(repository, new FixedRandom(0));

        var result = await selector.SelectAsync(Guid.NewGuid(), "en", 4);

        Assert.True(result.Found);
        Assert.Equal("family-b", result.Variant!.FamilyKey);
    }

    [Fact]
    public async Task A_repeat_is_allowed_when_every_candidate_repeats()
    {
        var repository = new FakeCaseRepository
        {
            Variants = [Candidate("family-a", 4, "en")],
            LastFamily = "family-a"
        };
        var selector = new FallbackCaseSelector(repository, new FixedRandom(0));

        var result = await selector.SelectAsync(Guid.NewGuid(), "en", 4);

        Assert.True(result.Found);
        Assert.Equal("family-a", result.Variant!.FamilyKey);
    }

    [Theory]
    [InlineData("fr", 4)]
    [InlineData("en", 3)]
    [InlineData("en", 9)]
    public async Task Unsupported_configuration_returns_no_valid_case(string language, int playerCount)
    {
        var repository = new FakeCaseRepository { Variants = [Candidate("family-a", 4, "en")] };
        var selector = new FallbackCaseSelector(repository, new FixedRandom(0));

        var result = await selector.SelectAsync(Guid.NewGuid(), language, playerCount);

        Assert.False(result.Found);
    }

    private static CaseCandidate Candidate(string family, int playerCount, string language) =>
        new(Guid.NewGuid(), family, language, playerCount, "{}");

    private sealed class FixedRandom(int index) : IRandom
    {
        public int NextInt(int exclusiveUpperBound) => index % exclusiveUpperBound;
    }

    private sealed class FakeCaseRepository : ICaseRepository
    {
        public IReadOnlyList<CaseCandidate> Variants { get; init; } = [];
        public string? LastFamily { get; init; }

        public Task<IReadOnlyList<CaseCandidate>> GetPublishedCaseVariantsAsync(
            string language, int playerCount, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CaseCandidate>>(Variants.Where(candidate =>
                candidate.Language == language && candidate.PlayerCount == playerCount).ToArray());

        public Task<string?> GetLastCompletedCaseFamilyAsync(
            Guid roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(LastFamily);

        public Task<int> CountCompletePublishedFamiliesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<bool> IsLibraryEmptyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public void AddCaseTemplate(CaseTemplate template) => throw new NotSupportedException();
        public void AddCaseVersion(CaseVersion version) => throw new NotSupportedException();
        public void AddCaseVariants(IEnumerable<CaseVariant> variants) => throw new NotSupportedException();
        public void AddGameCase(GameCase gameCase) => throw new NotSupportedException();
    }
}
