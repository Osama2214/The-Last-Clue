using System.Text.RegularExpressions;

namespace LastClue.Application.Cases;

/// <summary>An error makes a case unplayable; a warning makes it weaker but still playable.</summary>
public enum ConsistencySeverity
{
    Warning,
    Error
}

/// <summary>One problem in the story logic of a case.</summary>
public sealed record ConsistencyIssue(string Code, ConsistencySeverity Severity, string Path, string Message);

public sealed record ConsistencyReport(IReadOnlyList<ConsistencyIssue> Issues)
{
    public bool IsPlayable => Issues.All(issue => issue.Severity != ConsistencySeverity.Error);
    public IEnumerable<ConsistencyIssue> Errors => Issues.Where(issue => issue.Severity == ConsistencySeverity.Error);
    public IEnumerable<ConsistencyIssue> Warnings => Issues.Where(issue => issue.Severity == ConsistencySeverity.Warning);
}

/// <summary>
/// Checks the story logic of a structurally valid case: that the solution and the clues point at
/// the criminal, that the case can be solved from what players see, that suspicion is spread, and
/// that the text is in the case's language. These checks read names in the text, so they catch
/// the common mistakes of a generated case, not every flaw a human reviewer would.
/// </summary>
public sealed partial class CaseConsistencyChecker
{
    /// <summary>
    /// Checks one case. <paramref name="strict"/> also requires the investigation content
    /// (hidden details, contradictions, abilities and events) that hand-written cases may lack but a
    /// generated case must have.
    /// </summary>
    public ConsistencyReport Check(CasePayload payload, bool strict = false)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var issues = new List<ConsistencyIssue>();
        var characters = payload.Characters ?? [];
        var criminal = characters.FirstOrDefault(character => character.Key == payload.CriminalKey);
        if (criminal is null)
            return new ConsistencyReport(issues);

        var clues = payload.Clues ?? [];
        var shared = clues.Where(clue => clue.Audience is "Public" or "Detectives").ToList();
        var contradictions = payload.Contradictions ?? [];
        var events = payload.Events ?? [];
        var timeline = string.Join('\n', (payload.Timeline ?? []).Select(entry => entry.Event));

        CheckLanguage(payload, issues);

        // Two suspects with the same first name make every clue about them ambiguous.
        foreach (var group in characters.GroupBy(character => FirstName(character.Name), StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Key.Length > 0 && group.Count() > 1))
        {
            Add(issues, "CONSISTENCY_NAMES_AMBIGUOUS", ConsistencySeverity.Error, "$.characters",
                $"Two characters share the first name '{group.Key}'. Give every suspect a distinct first name.");
        }

        if (!Names(payload.Solution, criminal))
            Add(issues, "CONSISTENCY_SOLUTION_CRIMINAL", ConsistencySeverity.Error, "$.solution",
                $"The solution must name the criminal, {criminal.Name}.");

        foreach (var other in characters.Where(character => character.Key != criminal.Key))
        {
            if (!Names(timeline, other))
                Add(issues, "CONSISTENCY_TIMELINE_COVERAGE", ConsistencySeverity.Warning, "$.timeline",
                    $"The timeline never mentions {other.Name}; their alibi cannot be checked.");
        }

        if (!Names(timeline, criminal))
            Add(issues, "CONSISTENCY_TIMELINE_CRIMINAL", ConsistencySeverity.Error, "$.timeline",
                $"The timeline must show what the criminal, {criminal.Name}, really did.");

        // Solvable: something players can see from round 2 on must point at the criminal.
        var pointers = shared.Where(clue => clue.Round >= 2).SelectMany(clue => new[] { clue.Body, clue.Detail })
            .Concat(contradictions.Select(entry => entry.Reveal))
            .Concat(events.Where(entry => entry.Round >= 2).Select(entry => entry.Text));
        if (!pointers.Any(text => Names(text, criminal)))
            Add(issues, "CONSISTENCY_UNSOLVABLE", ConsistencySeverity.Error, "$.clues",
                $"No clue from round 2 on, no hidden detail and no contradiction mentions {criminal.Name}, so the detectives cannot reach the solution.");

        // A first-round public clue that names only the criminal gives the case away.
        for (var index = 0; index < clues.Count; index++)
        {
            var clue = clues[index];
            if (clue.Round != 1 || clue.Audience != "Public" || !Names(clue.Body, criminal)) continue;
            if (characters.Any(other => other.Key != criminal.Key && Names(clue.Body, other))) continue;
            Add(issues, "CONSISTENCY_EARLY_LEAK", ConsistencySeverity.Warning, $"$.clues[{index}]",
                $"The first-round public clue '{clue.Key}' points only at the criminal. Mention another suspect too, or move it to a later round.");
        }

        // Suspicion: at least one innocent should look guilty for a while.
        if (!characters.Where(character => character.Key != criminal.Key)
                .Any(innocent => shared.Any(clue => Names(clue.Body, innocent))))
            Add(issues, "CONSISTENCY_NO_SUSPICION", ConsistencySeverity.Warning, "$.clues",
                "No shared clue mentions an innocent suspect, so there is no false trail.");

        foreach (var group in clues.Select((clue, index) => (clue, index))
                     .GroupBy(item => Normalize(item.clue.Body))
                     .Where(group => group.Key.Length > 0 && group.Count() > 1))
        {
            Add(issues, "CONSISTENCY_CLUE_DUPLICATE", ConsistencySeverity.Error, $"$.clues[{group.Last().index}]",
                $"The clues {string.Join(" and ", group.Select(item => "'" + item.clue.Key + "'"))} say the same thing.");
        }

        if (contradictions.Count > 0 && !contradictions.Any(entry => Names(entry.Reveal, criminal)))
            Add(issues, "CONSISTENCY_CONTRADICTIONS_IDLE", ConsistencySeverity.Warning, "$.contradictions",
                "No contradiction exposes the criminal's story.");

        // Every time a script or clue quotes must exist in the true timeline or be a lie the case knows about.
        var times = (payload.Timeline ?? []).Select(entry => entry.Time).ToHashSet(StringComparer.Ordinal);
        if (payload.Scripts is not null && payload.Scripts.TryGetValue(criminal.Key, out var criminalScript)
            && times.Count > 0 && !TimePattern().Matches(criminalScript).Any())
            Add(issues, "CONSISTENCY_COVER_STORY_VAGUE", ConsistencySeverity.Warning, $"$.scripts.{criminal.Key}",
                "The criminal's script gives no times, so their cover story cannot be tested against the timeline.");

        if (strict)
            CheckInvestigationContent(payload, characters, clues, contradictions, events, issues);

        return new ConsistencyReport(issues);
    }

    private static void CheckInvestigationContent(
        CasePayload payload,
        IReadOnlyList<CaseCharacter> characters,
        IReadOnlyList<CaseClue> clues,
        IReadOnlyList<CaseContradiction> contradictions,
        IReadOnlyList<CaseEvent> events,
        List<ConsistencyIssue> issues)
    {
        if (clues.Count(clue => clue.Detail is not null) < 2)
            Add(issues, "CONSISTENCY_DETAILS_MISSING", ConsistencySeverity.Error, "$.clues",
                "Give at least two Public or Detectives clues a hidden 'detail' that examining them reveals.");
        if (contradictions.Count < 1)
            Add(issues, "CONSISTENCY_CONTRADICTIONS_MISSING", ConsistencySeverity.Error, "$.contradictions",
                "Add at least one contradiction between two shared clues.");
        foreach (var character in characters.Where(character => character.Ability is null))
            Add(issues, "CONSISTENCY_ABILITY_MISSING", ConsistencySeverity.Error, "$.characters",
                $"Give {character.Name} an ability (examine, timeline or testify).");
        if (events.Count < 3 || events.Select(entry => entry.Round).Distinct().Count() < 2)
            Add(issues, "CONSISTENCY_EVENTS_MISSING", ConsistencySeverity.Error, "$.events",
                "Add at least three events spread over at least two rounds.");
        if (clues.Count < payload.PlayerCount + 3)
            Add(issues, "CONSISTENCY_CLUES_FEW", ConsistencySeverity.Error, "$.clues",
                $"Write at least {payload.PlayerCount + 3} clues so every round has something to discuss.");
    }

    private static void CheckLanguage(CasePayload payload, List<ConsistencyIssue> issues)
    {
        if (payload.Language != "ar") return;
        var texts = new[] { ("$.briefing", payload.Briefing), ("$.solution", payload.Solution) }
            .Concat((payload.Clues ?? []).Select((clue, index) => ($"$.clues[{index}].body", clue.Body)));
        foreach (var (path, text) in texts)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var letters = text.Count(char.IsLetter);
            var arabic = text.Count(ch => ch is >= '؀' and <= 'ۿ');
            if (letters > 0 && arabic * 2 < letters)
            {
                Add(issues, "CONSISTENCY_LANGUAGE", ConsistencySeverity.Error, path,
                    "This text must be written in Arabic.");
                return;
            }
        }
    }

    /// <summary>
    /// The text points at the character: by full name, first name, key, or the job word that opens
    /// their role ("the porter"). Arabic marks and the article are ignored.
    /// </summary>
    private static bool Names(string? text, CaseCharacter character)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var plain = Plain(text);
        return Handles(character).Any(handle => plain.Contains(handle, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> Handles(CaseCharacter character)
    {
        var name = Plain(character.Name);
        if (name.Length > 0) yield return name;
        var first = Plain(FirstName(character.Name));
        if (first.Length >= 3) yield return first;
        var key = character.Key.Replace('-', ' ').Replace('_', ' ');
        if (key.Length >= 4) yield return key;
        var role = Plain(character.RoleDescription).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim('.', ',', '،', ':', ';'))
            .FirstOrDefault(word => !Articles.Contains(word.ToLowerInvariant()));
        if (role is not null)
        {
            if (role.StartsWith("ال", StringComparison.Ordinal) && role.Length > 4) role = role[2..];
            if (role.Length >= 3) yield return role;
        }
    }

    private static readonly string[] Articles = ["the", "a", "an", "his", "her", "their", "former", "new", "old", "young", "head", "chief", "senior", "junior"];

    /// <summary>Text without Arabic short-vowel marks or tatweel, so spellings with and without them match.</summary>
    private static string Plain(string? text) =>
        new((text ?? string.Empty).Where(ch => ch is not (>= '\u064B' and <= '\u065F') and not '\u0670' and not '\u0640').ToArray());

    private static string FirstName(string? name)
    {
        var parts = (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // Titles and Arabic kunya words are not names on their own.
        var skip = new[] { "mr", "mrs", "ms", "dr", "miss", "sir", "lady", "abu", "umm", "أبو", "أم", "د.", "السيد", "السيدة" };
        return parts.FirstOrDefault(part => !skip.Contains(part.TrimEnd('.').ToLowerInvariant())) ?? string.Empty;
    }

    private static string Normalize(string? text) =>
        WhitespacePattern().Replace((text ?? string.Empty).Trim().ToLowerInvariant(), " ");

    private static void Add(List<ConsistencyIssue> issues, string code, ConsistencySeverity severity, string path, string message) =>
        issues.Add(new ConsistencyIssue(code, severity, path, message));

    [GeneratedRegex(@"\b\d{1,2}:\d{2}\b", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespacePattern();
}
