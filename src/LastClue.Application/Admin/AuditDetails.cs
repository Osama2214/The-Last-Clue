using System.Text.Json;
using System.Text.RegularExpressions;

namespace LastClue.Application.Admin;

/// <summary>
/// The only way to put details into an audit row. It accepts a fixed set of keys and only
/// ids, numbers, flags and short identifiers as values, so payloads, scripts, solutions,
/// passwords or keys can never reach the audit log.
/// </summary>
public sealed partial class AuditDetails
{
    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "families", "variants", "validatedVariants", "versionNo", "previousVersionNo",
        "caseKey", "templateId", "versionId", "blocked", "settingsVersionNo", "status",
        "previousStatus", "playerCount", "language", "issues"
    };

    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

    public static AuditDetails Empty => new();

    public AuditDetails With(string key, int value) => Set(key, value);

    public AuditDetails With(string key, long value) => Set(key, value);

    public AuditDetails With(string key, bool value) => Set(key, value);

    public AuditDetails With(string key, Guid value) => Set(key, value);

    public AuditDetails With(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 64 || !IdentifierPattern().IsMatch(value))
            throw new ArgumentException($"Audit detail '{key}' must be a short identifier.", nameof(value));
        return Set(key, value);
    }

    public string ToJson() => JsonSerializer.Serialize(_values);

    private AuditDetails Set(string key, object value)
    {
        if (!AllowedKeys.Contains(key))
            throw new ArgumentException($"Audit detail '{key}' is not on the allowed list.", nameof(key));
        _values[key] = value;
        return this;
    }

    [GeneratedRegex("^[A-Za-z0-9._:-]+$")]
    private static partial Regex IdentifierPattern();
}
