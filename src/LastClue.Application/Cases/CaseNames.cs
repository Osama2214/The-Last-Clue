namespace LastClue.Application.Cases;

/// <summary>
/// Puts the players' own names into the story: every character name the case uses (in the
/// briefing, the scripts, the clues, the timeline and the solution) becomes the name of the
/// player who plays that character. Names are replaced longest first, so a short name never
/// cuts into a longer one; Arabic prefixes stay attached ("و" + name keeps its "و").
/// </summary>
public sealed class CaseNames
{
    private readonly KeyValuePair<string, string>[] swaps;

    private CaseNames(KeyValuePair<string, string>[] swaps) => this.swaps = swaps;

    /// <summary>No swaps: text comes back as it is.</summary>
    public static CaseNames None { get; } = new([]);

    /// <param name="payload">The case, for each character's name by key.</param>
    /// <param name="players">Each player's character key and display name.</param>
    public static CaseNames For(CasePayload? payload, IEnumerable<(string? CharacterKey, string? PlayerName)> players)
    {
        if (payload?.Characters is null) return None;
        var byKey = payload.Characters
            .Where(character => !string.IsNullOrWhiteSpace(character.Key) && !string.IsNullOrWhiteSpace(character.Name))
            .GroupBy(character => character.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Name.Trim(), StringComparer.Ordinal);

        var swaps = players
            .Where(player => player.CharacterKey is not null && !string.IsNullOrWhiteSpace(player.PlayerName))
            .Select(player => byKey.TryGetValue(player.CharacterKey!, out var name)
                ? new KeyValuePair<string, string>(name, player.PlayerName!.Trim())
                : default)
            .Where(swap => swap.Key is not null && swap.Key != swap.Value)
            .DistinctBy(swap => swap.Key, StringComparer.Ordinal)
            .OrderByDescending(swap => swap.Key.Length)
            .ToArray();
        return swaps.Length == 0 ? None : new CaseNames(swaps);
    }

    public string Apply(string? text)
    {
        if (string.IsNullOrEmpty(text) || swaps.Length == 0) return text ?? string.Empty;
        // One pass with placeholders, so a player's name that matches another character's name is not swapped twice.
        var result = text;
        for (var index = 0; index < swaps.Length; index++)
            result = result.Replace(swaps[index].Key, "\u0001" + index + "\u0002", StringComparison.Ordinal);
        for (var index = 0; index < swaps.Length; index++)
            result = result.Replace("\u0001" + index + "\u0002", swaps[index].Value, StringComparison.Ordinal);
        return result;
    }
}
