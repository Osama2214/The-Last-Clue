using System.Text.Json;
using System.Text.Json.Serialization;
using LastClue.Application.Exceptions;

namespace LastClue.Application.Settings;

/// <summary>
/// Parses and checks a settings document. Every problem is reported against its field path
/// (for example <c>phaseSeconds.briefing</c> or <c>ranks[2].minPoints</c>) so the admin form can
/// show each message next to the field that caused it.
/// </summary>
public static class SettingsValidator
{
    public static readonly string[] Metrics = ["completedGames", "detectiveWins", "criminalWins"];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static GameSettings Parse(string json)
    {
        GameSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<GameSettings>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            var path = FieldPath(exception.Path);
            throw new ValidationException(
                "Settings JSON does not match the required fields.",
                path is null ? null : new Dictionary<string, string> { [path] = "This value is missing or has the wrong type." });
        }

        if (settings is null)
            throw new ValidationException("Settings must be a JSON object.");

        var errors = Validate(settings);
        if (errors.Count > 0)
            throw new ValidationException(errors.Values.First(), errors);
        return settings;
    }

    /// <summary>All rule violations in the settings, keyed by field path. Empty when valid.</summary>
    public static IReadOnlyDictionary<string, string> Validate(GameSettings settings)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        var phases = settings.PhaseSeconds;
        Positive(errors, "phaseSeconds.briefing", phases.Briefing);
        Positive(errors, "phaseSeconds.statements", phases.Statements);
        Positive(errors, "phaseSeconds.questioning", phases.Questioning);
        Positive(errors, "phaseSeconds.clueRelease", phases.ClueRelease);
        Positive(errors, "phaseSeconds.accusation", phases.Accusation);

        var limits = settings.TextLimits;
        Range(errors, "textLimits.statement", limits.Statement, 1, 1000);
        Range(errors, "textLimits.question", limits.Question, 1, 300);
        Range(errors, "textLimits.answer", limits.Answer, 1, 1000);

        if (settings.Ranks.Count == 0)
            errors["ranks"] = "At least one rank is required.";

        var rankCodes = new HashSet<string>(StringComparer.Ordinal);
        int? previousThreshold = null;
        for (var index = 0; index < settings.Ranks.Count; index++)
        {
            var rank = settings.Ranks[index];
            var prefix = $"ranks[{index}]";
            if (rank is null)
            {
                errors[prefix] = "This rank is empty.";
                continue;
            }

            Definition(errors, prefix, rank.Code, rank.Name, rankCodes);
            if (rank.MinPoints <= previousThreshold)
                errors[prefix + ".minPoints"] = "Rank thresholds must be strictly ascending.";
            previousThreshold = rank.MinPoints;
        }

        var achievementCodes = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < settings.Achievements.Count; index++)
        {
            var achievement = settings.Achievements[index];
            var prefix = $"achievements[{index}]";
            if (achievement is null)
            {
                errors[prefix] = "This achievement is empty.";
                continue;
            }

            Definition(errors, prefix, achievement.Code, achievement.Name, achievementCodes);
            if (!Metrics.Contains(achievement.Criteria.Metric, StringComparer.Ordinal))
                errors[prefix + ".criteria.metric"] = "Choose a supported metric.";
            if (achievement.Criteria.Minimum <= 0)
                errors[prefix + ".criteria.minimum"] = "The target must be a positive number.";
        }

        return errors;
    }

    public static string SerializeCriteria(AchievementCriteria criteria) =>
        JsonSerializer.Serialize(criteria, JsonOptions);

    private static void Positive(Dictionary<string, string> errors, string field, int value)
    {
        if (value <= 0)
            errors[field] = "Phase durations must be positive.";
    }

    private static void Range(Dictionary<string, string> errors, string field, int value, int min, int max)
    {
        if (value < min || value > max)
            errors[field] = $"Must be between {min} and {max}.";
    }

    private static void Definition(
        Dictionary<string, string> errors, string prefix, string code, string name, HashSet<string> seen)
    {
        if (!(code.Length is >= 1 and <= 40
              && code.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            errors[prefix + ".code"] = "Use 1-40 lowercase letters, digits or hyphens.";
        else if (!seen.Add(code))
            errors[prefix + ".code"] = "Codes must be unique.";

        if (string.IsNullOrWhiteSpace(name) || name.Length > 80)
            errors[prefix + ".name"] = "Enter a name of up to 80 characters.";
    }

    /// <summary>Turns a System.Text.Json path such as <c>$.ranks[1].minPoints</c> into a field key.</summary>
    private static string? FieldPath(string? jsonPath)
    {
        if (string.IsNullOrEmpty(jsonPath) || jsonPath == "$")
            return null;
        var path = jsonPath.StartsWith("$.", StringComparison.Ordinal) ? jsonPath[2..] : jsonPath.TrimStart('$');
        return path.Length == 0 ? null : path;
    }
}
