using System.Text.Json;
using System.Text.Json.Serialization;
using LastClue.Application.Exceptions;
using LastClue.Application.Settings;

namespace LastClue.Application.Gameplay;

/// <summary>
/// Parses and validates the criteria stored on an achievement definition. The shape is the one
/// <see cref="SettingsValidator.SerializeCriteria"/> writes: <c>{ metric, minimum }</c>. A retired
/// metric still parses, so older games keep working; it measures 0 and is never earned.
/// </summary>
public static class AchievementCriteriaParser
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static AchievementCriteria Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ValidationException("Achievement criteria are missing.");

        AchievementCriteria? criteria;
        try
        {
            criteria = JsonSerializer.Deserialize<AchievementCriteria>(json, JsonOptions);
        }
        catch (JsonException)
        {
            throw new ValidationException("Achievement criteria do not match the required fields.");
        }

        if (criteria is null || criteria.Minimum <= 0
            || !(SettingsValidator.Metrics.Contains(criteria.Metric, StringComparer.Ordinal)
                 || SettingsValidator.IsRetired(criteria.Metric)))
        {
            throw new ValidationException("Achievement criteria require a supported metric and a positive target.");
        }

        return criteria;
    }
}
