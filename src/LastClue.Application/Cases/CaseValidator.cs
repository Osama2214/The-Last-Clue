using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LastClue.Application.Cases;

/// <summary>
/// Validates the structure and references of a case payload. The same instance is used by
/// the AI worker, the fallback selector and the administration bootstrap endpoint.
/// </summary>
/// <remarks>
/// Structural validation cannot prove that a mystery is solvable or that no clue leaks the
/// criminal. Those remain human review checks; this class only rejects malformed,
/// incomplete, oversized or internally inconsistent payloads.
/// </remarks>
public sealed partial class CaseValidator
{
    /// <summary>The largest accepted payload, in UTF-8 bytes.</summary>
    public const int MaximumPayloadBytes = 64 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static readonly string[] RootFields =
    [
        "language", "playerCount", "briefing", "characters", "criminalKey",
        "scripts", "timeline", "solution", "clues"
    ];

    private static readonly string[] CharacterFields = ["key", "name", "roleDescription"];
    private static readonly string[] TimelineFields = ["time", "event"];
    private static readonly string[] ClueFields = ["key", "round", "audience", "characterKey", "body"];

    [GeneratedRegex("^[a-z][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>
    /// Validates one payload. <paramref name="expectedLanguage"/> and
    /// <paramref name="expectedPlayerCount"/> are optional; supply them when the caller
    /// already knows the room configuration so a mismatch is rejected before storage.
    /// </summary>
    public ValidationReport Validate(
        string? payloadJson,
        string? expectedLanguage = null,
        int? expectedPlayerCount = null)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(payloadJson))
            return ValidationReport.Invalid("CASE_REQUIRED", "The case payload is empty.");

        if (Encoding.UTF8.GetByteCount(payloadJson) > MaximumPayloadBytes)
            return ValidationReport.Invalid("CASE_TOO_LARGE", "The case payload exceeds the accepted size.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payloadJson, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException)
        {
            return ValidationReport.Invalid("CASE_JSON_INVALID", "The case payload is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ValidationReport.Invalid("CASE_SHAPE_INVALID", "The case payload must be a JSON object.");

            RequireFields(root, "$", RootFields, "CASE_REQUIRED", issues);
            RejectUnknownFields(root, "$", RootFields, "CASE_UNKNOWN_FIELD", issues);
            RejectDuplicateFields(root, "$", "CASE_DUPLICATE_FIELD", issues);
            ValidateNestedShape(root, issues);

            if (issues.Count > 0)
                return ValidationReport.Invalid(issues);

            CasePayload payload;
            try
            {
                payload = root.Deserialize<CasePayload>(JsonOptions)
                    ?? throw new JsonException("The payload deserialized to null.");
            }
            catch (JsonException exception)
            {
                return ValidationReport.Invalid("CASE_SHAPE_INVALID",
                    string.IsNullOrEmpty(exception.Path) ? "$" : "$." + exception.Path,
                    "The case payload does not match the required fields.");
            }

            ValidateLanguage(payload, expectedLanguage, issues);
            ValidatePlayerCount(payload, expectedPlayerCount, issues);
            ValidateCharacters(payload, issues);
            ValidateCriminal(payload, issues);
            ValidateScripts(payload, root, issues);
            ValidateTimeline(payload, issues);
            ValidateSolution(payload, issues);
            ValidateClues(payload, issues);
        }

        return issues.Count == 0 ? ValidationReport.Valid() : ValidationReport.Invalid(issues);
    }

    private static void ValidateLanguage(CasePayload payload, string? expectedLanguage, List<ValidationIssue> issues)
    {
        if (!CaseRules.IsSupportedLanguage(payload.Language))
        {
            issues.Add(new ValidationIssue("CASE_LANGUAGE_UNSUPPORTED", "$.language",
                "The case language must be 'en' or 'ar'."));
            return;
        }

        if (expectedLanguage is not null && !string.Equals(payload.Language, expectedLanguage, StringComparison.Ordinal))
        {
            issues.Add(new ValidationIssue("CASE_LANGUAGE_MISMATCH", "$.language",
                $"The case language must be '{expectedLanguage}'."));
        }
    }

    private static void ValidatePlayerCount(
        CasePayload payload, int? expectedPlayerCount, List<ValidationIssue> issues)
    {
        if (!CaseRules.IsSupportedPlayerCount(payload.PlayerCount))
        {
            issues.Add(new ValidationIssue("CASE_PLAYER_COUNT_RANGE", "$.playerCount",
                "The case player count must be between 4 and 8."));
            return;
        }

        if (expectedPlayerCount is { } expected && payload.PlayerCount != expected)
        {
            issues.Add(new ValidationIssue("CASE_PLAYER_COUNT_MISMATCH", "$.playerCount",
                $"The case must be written for {expected} players."));
        }
    }

    private static void ValidateCharacters(CasePayload payload, List<ValidationIssue> issues)
    {
        if (payload.Characters is null || payload.Characters.Count == 0)
        {
            issues.Add(new ValidationIssue("CASE_CHARACTERS_EMPTY", "$.characters",
                "At least one suspect character is required."));
            return;
        }

        if (CaseRules.IsSupportedPlayerCount(payload.PlayerCount))
        {
            var expected = CaseRules.SuspectCount(payload.PlayerCount);
            if (payload.Characters.Count != expected)
            {
                issues.Add(new ValidationIssue("CASE_CHARACTER_COUNT", "$.characters",
                    $"A {payload.PlayerCount}-player case needs exactly {expected} suspect characters."));
            }
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < payload.Characters.Count; index++)
        {
            var character = payload.Characters[index];
            var path = $"$.characters[{index}]";

            if (string.IsNullOrWhiteSpace(character.Key) || !KeyPattern().IsMatch(character.Key))
            {
                issues.Add(new ValidationIssue("CASE_CHARACTER_KEY_INVALID", path + ".key",
                    "Character keys must start with a lowercase letter and use only lowercase letters, digits, '_' or '-'."));
            }
            else if (character.Key.Length > 40)
            {
                issues.Add(new ValidationIssue("CASE_CHARACTER_KEY_INVALID", path + ".key",
                    "Character keys are limited to 40 characters."));
            }
            else if (!keys.Add(character.Key))
            {
                issues.Add(new ValidationIssue("CASE_CHARACTER_KEY_DUPLICATE", path + ".key",
                    "Character keys must be unique."));
            }

            if (string.IsNullOrWhiteSpace(character.Name))
                issues.Add(new ValidationIssue("CASE_CHARACTER_NAME_EMPTY", path + ".name",
                    "Each character needs a name."));

            if (string.IsNullOrWhiteSpace(character.RoleDescription))
                issues.Add(new ValidationIssue("CASE_CHARACTER_ROLE_EMPTY", path + ".roleDescription",
                    "Each character needs a public role description."));
        }
    }

    private static void ValidateCriminal(CasePayload payload, List<ValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(payload.CriminalKey) || !KeyPattern().IsMatch(payload.CriminalKey))
        {
            issues.Add(new ValidationIssue("CASE_CRIMINAL_KEY_INVALID", "$.criminalKey",
                "The criminal key must be a valid character key."));
            return;
        }

        if (payload.Characters?.All(character => character.Key != payload.CriminalKey) != false)
        {
            issues.Add(new ValidationIssue("CASE_CRIMINAL_UNKNOWN", "$.criminalKey",
                "The criminal key must identify one of the suspect characters."));
        }
    }

    private static void ValidateScripts(CasePayload payload, JsonElement root, List<ValidationIssue> issues)
    {
        if (payload.Scripts is null || payload.Scripts.Count == 0)
        {
            issues.Add(new ValidationIssue("CASE_SCRIPTS_EMPTY", "$.scripts",
                "One private script per suspect is required."));
            return;
        }

        if (root.TryGetProperty("scripts", out var scriptsElement))
            RejectDuplicateFields(scriptsElement, "$.scripts", "CASE_SCRIPT_KEY_DUPLICATE", issues);

        var characterKeys = payload.Characters?
            .Where(character => !string.IsNullOrWhiteSpace(character.Key))
            .Select(character => character.Key)
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

        if (payload.Scripts.Count != characterKeys.Count)
        {
            issues.Add(new ValidationIssue("CASE_SCRIPTS_COUNT", "$.scripts",
                "The scripts collection must contain exactly one script per suspect character."));
        }

        foreach (var key in payload.Scripts.Keys)
        {
            if (!characterKeys.Contains(key))
            {
                issues.Add(new ValidationIssue("CASE_SCRIPT_KEY_UNKNOWN", "$.scripts." + key,
                    "Every script key must identify a suspect character."));
            }
        }

        foreach (var key in characterKeys)
        {
            if (!payload.Scripts.ContainsKey(key))
            {
                issues.Add(new ValidationIssue("CASE_SCRIPT_MISSING", "$.scripts." + key,
                    "Every suspect character needs a private script."));
            }
        }

        foreach (var (key, script) in payload.Scripts)
        {
            if (string.IsNullOrWhiteSpace(script))
            {
                issues.Add(new ValidationIssue("CASE_SCRIPT_EMPTY", "$.scripts." + key,
                    "A private script cannot be empty."));
            }
        }
    }

    private static void ValidateTimeline(CasePayload payload, List<ValidationIssue> issues)
    {
        if (payload.Timeline is null || payload.Timeline.Count == 0)
        {
            issues.Add(new ValidationIssue("CASE_TIMELINE_EMPTY", "$.timeline",
                "A hidden timeline is required."));
            return;
        }

        if (payload.Timeline.Count > CaseRules.MaximumTimelineEntries)
        {
            issues.Add(new ValidationIssue("CASE_TIMELINE_TOO_LONG", "$.timeline",
                $"A timeline is limited to {CaseRules.MaximumTimelineEntries} entries."));
        }

        TimeOnly? previous = null;
        for (var index = 0; index < payload.Timeline.Count; index++)
        {
            var entry = payload.Timeline[index];
            var path = $"$.timeline[{index}]";

            if (!TimeOnly.TryParseExact(entry.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                issues.Add(new ValidationIssue("CASE_TIMELINE_TIME_INVALID", path + ".time",
                    "Timeline times must use the 24-hour HH:mm format."));
            }
            else if (previous is { } earlier && time < earlier)
            {
                issues.Add(new ValidationIssue("CASE_TIMELINE_ORDER", path + ".time",
                    "Timeline entries must be in chronological order."));
            }
            else
            {
                previous = time;
            }

            if (string.IsNullOrWhiteSpace(entry.Event))
            {
                issues.Add(new ValidationIssue("CASE_TIMELINE_EVENT_EMPTY", path + ".event",
                    "Each timeline entry needs an event description."));
            }
        }
    }

    private static void ValidateSolution(CasePayload payload, List<ValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(payload.Solution))
        {
            issues.Add(new ValidationIssue("CASE_SOLUTION_EMPTY", "$.solution",
                "A hidden solution is required."));
        }
    }

    private static void ValidateClues(CasePayload payload, List<ValidationIssue> issues)
    {
        if (payload.Clues is null || payload.Clues.Count == 0)
        {
            issues.Add(new ValidationIssue("CASE_CLUES_EMPTY", "$.clues",
                "At least one clue per round is required."));
            return;
        }

        if (payload.Clues.Count > CaseRules.MaximumClueCount)
        {
            issues.Add(new ValidationIssue("CASE_CLUES_TOO_MANY", "$.clues",
                $"A case is limited to {CaseRules.MaximumClueCount} clues."));
        }

        var characterKeys = payload.Characters?
            .Select(character => character.Key)
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        var clueKeys = new HashSet<string>(StringComparer.Ordinal);
        var rounds = new HashSet<int>();

        for (var index = 0; index < payload.Clues.Count; index++)
        {
            var clue = payload.Clues[index];
            var path = $"$.clues[{index}]";

            if (string.IsNullOrWhiteSpace(clue.Key) || !KeyPattern().IsMatch(clue.Key))
            {
                issues.Add(new ValidationIssue("CASE_CLUE_KEY_INVALID", path + ".key",
                    "Clue keys must start with a lowercase letter and use only lowercase letters, digits, '_' or '-'."));
            }
            else if (clue.Key.Length > 40)
            {
                issues.Add(new ValidationIssue("CASE_CLUE_KEY_INVALID", path + ".key",
                    "Clue keys are limited to 40 characters."));
            }
            else if (!clueKeys.Add(clue.Key))
            {
                issues.Add(new ValidationIssue("CASE_CLUE_KEY_DUPLICATE", path + ".key",
                    "Clue keys must be unique."));
            }

            if (clue.Round is < 1 or > 3)
            {
                issues.Add(new ValidationIssue("CASE_CLUE_ROUND_INVALID", path + ".round",
                    "Clue rounds must be 1, 2 or 3."));
            }
            else
            {
                rounds.Add(clue.Round);
            }

            switch (clue.Audience)
            {
                case "Public":
                case "Detectives":
                    if (clue.CharacterKey is not null)
                    {
                        issues.Add(new ValidationIssue("CASE_CLUE_CHARACTER_NOT_ALLOWED", path + ".characterKey",
                            "Only Character clues may name a characterKey."));
                    }
                    break;
                case "Character":
                    if (string.IsNullOrWhiteSpace(clue.CharacterKey) || !KeyPattern().IsMatch(clue.CharacterKey))
                    {
                        issues.Add(new ValidationIssue("CASE_CLUE_CHARACTER_REQUIRED", path + ".characterKey",
                            "A Character clue must name its recipient character."));
                    }
                    else if (!characterKeys.Contains(clue.CharacterKey))
                    {
                        issues.Add(new ValidationIssue("CASE_CLUE_CHARACTER_UNKNOWN", path + ".characterKey",
                            "The clue recipient must be one of the suspect characters."));
                    }
                    break;
                default:
                    issues.Add(new ValidationIssue("CASE_CLUE_AUDIENCE_INVALID", path + ".audience",
                        "Clue audience must be Public, Detectives or Character."));
                    break;
            }

            if (string.IsNullOrWhiteSpace(clue.Body))
            {
                issues.Add(new ValidationIssue("CASE_CLUE_BODY_EMPTY", path + ".body",
                    "A clue body cannot be empty."));
            }
            else if (clue.Body.Length > CaseRules.MaximumClueBodyLength)
            {
                issues.Add(new ValidationIssue("CASE_CLUE_BODY_TOO_LONG", path + ".body",
                    $"A clue body is limited to {CaseRules.MaximumClueBodyLength} characters."));
            }
        }

        foreach (var round in new[] { 1, 2, 3 })
        {
            if (!rounds.Contains(round))
            {
                issues.Add(new ValidationIssue("CASE_CLUE_ROUND_MISSING", "$.clues",
                    $"Round {round} needs at least one clue."));
            }
        }
    }

    private static void ValidateNestedShape(JsonElement root, List<ValidationIssue> issues)
    {
        if (root.TryGetProperty("characters", out var characters))
        {
            if (characters.ValueKind != JsonValueKind.Array)
            {
                issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", "$.characters",
                    "The characters field must be an array."));
            }
            else
            {
                var index = 0;
                foreach (var character in characters.EnumerateArray())
                {
                    var path = $"$.characters[{index++}]";
                    if (character.ValueKind != JsonValueKind.Object)
                    {
                        issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", path,
                            "Each character must be a JSON object."));
                        continue;
                    }

                    RequireFields(character, path, CharacterFields, "CASE_REQUIRED", issues);
                    RejectUnknownFields(character, path, CharacterFields, "CASE_UNKNOWN_FIELD", issues);
                    RejectDuplicateFields(character, path, "CASE_DUPLICATE_FIELD", issues);
                }
            }
        }

        if (root.TryGetProperty("scripts", out var scripts) && scripts.ValueKind != JsonValueKind.Object)
        {
            issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", "$.scripts",
                "The scripts field must be a JSON object."));
        }

        if (root.TryGetProperty("timeline", out var timeline))
        {
            if (timeline.ValueKind != JsonValueKind.Array)
            {
                issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", "$.timeline",
                    "The timeline field must be an array."));
            }
            else
            {
                var index = 0;
                foreach (var entry in timeline.EnumerateArray())
                {
                    var path = $"$.timeline[{index++}]";
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", path,
                            "Each timeline entry must be a JSON object."));
                        continue;
                    }

                    RequireFields(entry, path, TimelineFields, "CASE_REQUIRED", issues);
                    RejectUnknownFields(entry, path, TimelineFields, "CASE_UNKNOWN_FIELD", issues);
                    RejectDuplicateFields(entry, path, "CASE_DUPLICATE_FIELD", issues);
                }
            }
        }

        if (root.TryGetProperty("clues", out var clues))
        {
            if (clues.ValueKind != JsonValueKind.Array)
            {
                issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", "$.clues",
                    "The clues field must be an array."));
            }
            else
            {
                var index = 0;
                foreach (var clue in clues.EnumerateArray())
                {
                    var path = $"$.clues[{index++}]";
                    if (clue.ValueKind != JsonValueKind.Object)
                    {
                        issues.Add(new ValidationIssue("CASE_SHAPE_INVALID", path,
                            "Each clue must be a JSON object."));
                        continue;
                    }

                    RequireFields(clue, path, ["key", "round", "audience", "body"], "CASE_REQUIRED", issues);
                    RejectUnknownFields(clue, path, ClueFields, "CASE_UNKNOWN_FIELD", issues);
                    RejectDuplicateFields(clue, path, "CASE_DUPLICATE_FIELD", issues);
                }
            }
        }
    }

    private static void RequireFields(
        JsonElement element, string path, string[] fields, string code, List<ValidationIssue> issues)
    {
        foreach (var field in fields)
        {
            if (!element.TryGetProperty(field, out _))
            {
                issues.Add(new ValidationIssue(code, path + "." + field,
                    $"The required field '{field}' is missing."));
            }
        }
    }

    private static void RejectUnknownFields(
        JsonElement element, string path, string[] allowed, string code, List<ValidationIssue> issues)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                issues.Add(new ValidationIssue(code, path + "." + property.Name,
                    $"The field '{property.Name}' is not part of the case schema."));
            }
        }
    }

    private static void RejectDuplicateFields(
        JsonElement element, string path, string code, List<ValidationIssue> issues)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                issues.Add(new ValidationIssue(code, path + "." + property.Name,
                    $"The field '{property.Name}' appears more than once."));
            }
        }
    }
}
