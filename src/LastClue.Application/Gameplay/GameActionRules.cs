using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Security;

namespace LastClue.Application.Gameplay;

/// <summary>Shared input rules for round actions. Limits come from the frozen settings.</summary>
public static class GameActionRules
{
    /// <summary>Trims action text and rejects an empty or over-limit value.</summary>
    public static string RequireText(string? value, int maxLength, string field)
    {
        if (maxLength < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength));
        }

        var text = InputRules.Trim(value);
        if (text.Length == 0)
        {
            throw new ValidationException($"{field} must not be empty.");
        }

        if (text.Length > maxLength)
        {
            throw new ValidationException($"{field} must be at most {maxLength} characters.");
        }

        return text;
    }

    /// <summary>Parses a phase name from the request body. Unknown names are invalid input.</summary>
    public static Phase ParsePhase(string? value)
    {
        if (Enum.TryParse<Phase>(value, true, out var phase) && Enum.IsDefined(phase))
        {
            return phase;
        }

        throw new ValidationException("The phase is invalid.");
    }
}
