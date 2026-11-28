using System.Text.Json;
using LastClue.Application.Cases;

namespace LastClue.Application.Tests;

/// <summary>
/// Validates every checked-in fallback variant with the production validator and checks that
/// the English and Arabic variants of the same player count carry the same clue chain.
/// </summary>
public sealed class FallbackCaseLibraryTests
{
    private static readonly CaseValidator Validator = new();

    [Fact]
    public void All_fifty_variants_pass_the_production_validator()
    {
        var root = RepositoryRoot();
        var files = Directory.GetFiles(Path.Combine(root, "data", "cases"), "*.json", SearchOption.AllDirectories);

        Assert.Equal(50, files.Length);

        var families = new Dictionary<string, List<JsonDocument>>();
        foreach (var file in files)
        {
            var json = File.ReadAllText(file);
            using var document = JsonDocument.Parse(json);
            var language = document.RootElement.GetProperty("language").GetString();
            var playerCount = document.RootElement.GetProperty("playerCount").GetInt32();

            var report = Validator.Validate(json, language, playerCount);
            Assert.True(report.IsValid,
                $"{file}: {string.Join(", ", report.Issues.Select(issue => issue.Code + " at " + issue.Path))}");

            var family = Path.GetFileName(Path.GetDirectoryName(file))!;
            if (!families.TryGetValue(family, out var variants))
                families[family] = variants = [];
            variants.Add(JsonDocument.Parse(json));
        }

        Assert.Equal(5, families.Count);
        Assert.All(families.Values, variants => Assert.Equal(10, variants.Count));
    }

    [Fact]
    public void English_and_arabic_variants_share_the_same_clue_chain()
    {
        var root = RepositoryRoot();
        var files = Directory.GetFiles(Path.Combine(root, "data", "cases"), "*.json", SearchOption.AllDirectories);

        var byFamily = files
            .Select(file => (Family: Path.GetFileName(Path.GetDirectoryName(file))!, File: file))
            .GroupBy(item => item.Family);

        foreach (var family in byFamily)
        {
            var byPlayerCount = family.GroupBy(item =>
                Path.GetFileName(item.File).Split('-')[0]);

            foreach (var group in byPlayerCount)
            {
                var english = group.Single(item => item.File.EndsWith("-en.json", StringComparison.Ordinal));
                var arabic = group.Single(item => item.File.EndsWith("-ar.json", StringComparison.Ordinal));

                using var englishDocument = JsonDocument.Parse(File.ReadAllText(english.File));
                using var arabicDocument = JsonDocument.Parse(File.ReadAllText(arabic.File));

                var englishClues = ClueShape(englishDocument.RootElement.GetProperty("clues"));
                var arabicClues = ClueShape(arabicDocument.RootElement.GetProperty("clues"));

                Assert.Equal(englishClues, arabicClues);
                Assert.Equal(
                    englishDocument.RootElement.GetProperty("criminalKey").GetString(),
                    arabicDocument.RootElement.GetProperty("criminalKey").GetString());
                Assert.Equal(
                    englishDocument.RootElement.GetProperty("characters").GetArrayLength(),
                    arabicDocument.RootElement.GetProperty("characters").GetArrayLength());
            }
        }
    }

    private static string[] ClueShape(JsonElement clues) =>
        clues.EnumerateArray()
            .Select(clue => string.Join("|",
                clue.GetProperty("key").GetString(),
                clue.GetProperty("round").GetInt32(),
                clue.GetProperty("audience").GetString(),
                clue.TryGetProperty("characterKey", out var character) ? character.GetString() : string.Empty))
            .ToArray();

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LastClue.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }
}
