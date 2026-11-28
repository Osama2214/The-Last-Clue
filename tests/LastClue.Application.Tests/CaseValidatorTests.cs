using System.Reflection;
using System.Text.Json.Nodes;
using LastClue.Application.Cases;

namespace LastClue.Application.Tests;

public sealed class CaseValidatorTests
{
    private static readonly CaseValidator Validator = new();

    private static string Sample
    {
        get
        {
            var assembly = typeof(CaseValidatorTests).Assembly;
            using var stream = assembly.GetManifestResourceStream("sample-harbor-log.json")
                ?? throw new InvalidOperationException("The sample case is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }

    [Fact]
    public void The_reviewed_sample_is_valid()
    {
        var report = Validator.Validate(Sample, "en", 4);

        Assert.True(report.IsValid, string.Join("; ", report.Issues.Select(issue => issue.Code)));
        Assert.Empty(report.Issues);
    }

    [Fact]
    public void Suspect_counts_match_four_to_eight_players()
    {
        Assert.Equal(3, CaseRules.SuspectCount(4));
        Assert.Equal(4, CaseRules.SuspectCount(5));
        Assert.Equal(4, CaseRules.SuspectCount(6));
        Assert.Equal(5, CaseRules.SuspectCount(7));
        Assert.Equal(6, CaseRules.SuspectCount(8));
        Assert.Equal(1, CaseRules.DetectiveCount(4));
        Assert.Equal(1, CaseRules.DetectiveCount(5));
        Assert.Equal(2, CaseRules.DetectiveCount(6));
        Assert.Equal(2, CaseRules.DetectiveCount(8));
    }

    [Theory]
    [InlineData("language", "fr", "CASE_LANGUAGE_UNSUPPORTED")]
    [InlineData("playerCount", 3, "CASE_PLAYER_COUNT_RANGE")]
    [InlineData("criminalKey", "nobody", "CASE_CRIMINAL_UNKNOWN")]
    [InlineData("criminalKey", "Bad Key", "CASE_CRIMINAL_KEY_INVALID")]
    [InlineData("solution", "", "CASE_SOLUTION_EMPTY")]
    public void Scalar_rule_violations_are_reported(string field, object value, string code)
    {
        var json = Mutate(root => root[field] = System.Text.Json.JsonSerializer.SerializeToNode(value)!);

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == code);
    }

    [Theory]
    [InlineData("CASE_LANGUAGE_MISMATCH")]
    [InlineData("CASE_PLAYER_COUNT_MISMATCH")]
    public void Expected_configuration_is_enforced(string code)
    {
        var report = code == "CASE_LANGUAGE_MISMATCH"
            ? Validator.Validate(Sample, "ar", 4)
            : Validator.Validate(Sample, "en", 5);

        Assert.Contains(report.Issues, issue => issue.Code == code);
    }

    [Fact]
    public void Missing_required_fields_are_reported()
    {
        var json = Mutate(root => root.AsObject().Remove("briefing"));

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_REQUIRED");
    }

    [Fact]
    public void Unknown_fields_are_rejected()
    {
        var json = Mutate(root => root["extra"] = "value");

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_UNKNOWN_FIELD");
    }

    [Fact]
    public void Invalid_json_is_rejected()
    {
        var report = Validator.Validate("{ not json");

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_JSON_INVALID");
    }

    [Fact]
    public void A_non_object_root_is_rejected()
    {
        var report = Validator.Validate("[]");

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_SHAPE_INVALID");
    }

    [Fact]
    public void An_oversized_payload_is_rejected()
    {
        var report = Validator.Validate(new string('a', CaseValidator.MaximumPayloadBytes + 1));

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_TOO_LARGE");
    }

    [Fact]
    public void A_character_count_mismatch_is_rejected()
    {
        var json = Mutate(root => root["characters"]!.AsArray().RemoveAt(2));

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CHARACTER_COUNT");
    }

    [Fact]
    public void Duplicate_character_keys_are_rejected()
    {
        var json = Mutate(root =>
        {
            var characters = root["characters"]!.AsArray();
            characters[1]!["key"] = characters[0]!["key"]!.GetValue<string>();
        });

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CHARACTER_KEY_DUPLICATE");
    }

    [Fact]
    public void Invalid_character_keys_are_rejected()
    {
        var json = Mutate(root => root["characters"]![0]!["key"] = "Bad Key");

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CHARACTER_KEY_INVALID");
    }

    [Fact]
    public void Empty_character_text_is_rejected()
    {
        var json = Mutate(root =>
        {
            root["characters"]![0]!["name"] = " ";
            root["characters"]![1]!["roleDescription"] = "";
        });

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CHARACTER_NAME_EMPTY");
        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CHARACTER_ROLE_EMPTY");
    }

    [Fact]
    public void A_missing_script_is_rejected()
    {
        var json = Mutate(root => root["scripts"]!.AsObject().Remove("technician"));

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_SCRIPT_MISSING");
        Assert.Contains(report.Issues, issue => issue.Code == "CASE_SCRIPTS_COUNT");
    }

    [Fact]
    public void An_unknown_script_key_is_rejected()
    {
        var json = Mutate(root => root["scripts"]!["nobody"] = "text");

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_SCRIPT_KEY_UNKNOWN");
    }

    [Fact]
    public void An_empty_script_is_rejected()
    {
        var json = Mutate(root => root["scripts"]!["curator"] = "");

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_SCRIPT_EMPTY");
    }

    [Fact]
    public void Duplicate_script_keys_are_rejected()
    {
        var json = Sample.Replace("\"curator\":", "\"curator\": \"duplicate\", \"curator\":", StringComparison.Ordinal);

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_SCRIPT_KEY_DUPLICATE");
    }

    [Fact]
    public void An_empty_timeline_is_rejected()
    {
        var json = Mutate(root => root["timeline"] = new JsonArray());

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_TIMELINE_EMPTY");
    }

    [Fact]
    public void Invalid_timeline_times_and_order_are_rejected()
    {
        var invalid = Mutate(root => root["timeline"]![0]!["time"] = "8:35");
        var unordered = Mutate(root =>
        {
            var timeline = root["timeline"]!.AsArray();
            (timeline[0], timeline[1]) = (timeline[1]!.DeepClone(), timeline[0]!.DeepClone());
        });

        Assert.Contains(Validator.Validate(invalid).Issues, issue => issue.Code == "CASE_TIMELINE_TIME_INVALID");
        Assert.Contains(Validator.Validate(unordered).Issues, issue => issue.Code == "CASE_TIMELINE_ORDER");
    }

    [Fact]
    public void An_empty_clue_list_is_rejected()
    {
        var json = Mutate(root => root["clues"] = new JsonArray());

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CLUES_EMPTY");
    }

    [Fact]
    public void Every_round_needs_a_clue()
    {
        var json = Mutate(root =>
        {
            var clues = root["clues"]!.AsArray();
            var roundTwo = clues.Where(clue => clue!["round"]!.GetValue<int>() == 2).ToArray();
            foreach (var clue in roundTwo)
                clues.Remove(clue);
        });

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CLUE_ROUND_MISSING");
    }

    [Fact]
    public void Duplicate_clue_keys_are_rejected()
    {
        var json = Mutate(root =>
        {
            var clues = root["clues"]!.AsArray();
            clues[1]!["key"] = clues[0]!["key"]!.GetValue<string>();
        });

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CLUE_KEY_DUPLICATE");
    }

    [Fact]
    public void Invalid_audiences_and_character_references_are_rejected()
    {
        var invalidAudience = Mutate(root => root["clues"]![0]!["audience"] = "Everyone");
        var missingCharacter = Mutate(root =>
        {
            root["clues"]![2]!["audience"] = "Character";
            root["clues"]![2]!.AsObject().Remove("characterKey");
        });
        var characterNotAllowed = Mutate(root => root["clues"]![0]!["characterKey"] = "curator");
        var unknownCharacter = Mutate(root => root["clues"]![2]!["characterKey"] = "nobody");

        Assert.Contains(Validator.Validate(invalidAudience).Issues, issue => issue.Code == "CASE_CLUE_AUDIENCE_INVALID");
        Assert.Contains(Validator.Validate(missingCharacter).Issues, issue => issue.Code == "CASE_CLUE_CHARACTER_REQUIRED");
        Assert.Contains(Validator.Validate(characterNotAllowed).Issues, issue => issue.Code == "CASE_CLUE_CHARACTER_NOT_ALLOWED");
        Assert.Contains(Validator.Validate(unknownCharacter).Issues, issue => issue.Code == "CASE_CLUE_CHARACTER_UNKNOWN");
    }

    [Fact]
    public void Empty_and_oversized_clue_bodies_are_rejected()
    {
        var empty = Mutate(root => root["clues"]![0]!["body"] = " ");
        var oversized = Mutate(root => root["clues"]![0]!["body"] = new string('a', CaseRules.MaximumClueBodyLength + 1));

        Assert.Contains(Validator.Validate(empty).Issues, issue => issue.Code == "CASE_CLUE_BODY_EMPTY");
        Assert.Contains(Validator.Validate(oversized).Issues, issue => issue.Code == "CASE_CLUE_BODY_TOO_LONG");
    }

    [Fact]
    public void Invalid_clue_rounds_are_rejected()
    {
        var json = Mutate(root => root["clues"]![0]!["round"] = 4);

        var report = Validator.Validate(json);

        Assert.Contains(report.Issues, issue => issue.Code == "CASE_CLUE_ROUND_INVALID");
    }

    [Fact]
    public void The_parser_reads_the_same_sample()
    {
        var payload = CasePayloadParser.Parse(Sample);

        Assert.NotNull(payload);
        Assert.Equal(3, payload!.Characters.Count);
        Assert.Equal("archivist", payload.CriminalKey);
        Assert.Equal(4, payload.Clues.Count);
    }

    private static string Mutate(Action<JsonNode> mutation)
    {
        var root = JsonNode.Parse(Sample)!.AsObject();
        mutation(root);
        return root.ToJsonString();
    }
}
