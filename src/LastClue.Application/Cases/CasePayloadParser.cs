using System.Text.Json;
using System.Text.Json.Serialization;

namespace LastClue.Application.Cases;

/// <summary>Strict parser for a case payload that already passed structural validation.</summary>
public static class CasePayloadParser
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    /// <summary>Parses a validated payload. Returns null when the JSON does not match the model.</summary>
    public static CasePayload? Parse(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
            return null;

        try
        {
            return JsonSerializer.Deserialize<CasePayload>(payloadJson, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
