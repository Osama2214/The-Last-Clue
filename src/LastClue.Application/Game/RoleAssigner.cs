using LastClue.Application.Cases;
using LastClue.Application.Domain;

namespace LastClue.Application.GameState;

/// <summary>One player's assigned role and character for a game.</summary>
public sealed record AssignedRole(
    string UserId,
    GameRole Role,
    string? CharacterKey,
    string PrivateScript);

/// <summary>
/// Assigns detectives, one criminal and innocent suspects for a supported room size. The
/// assignment is random and is used identically by activation and its tests.
/// </summary>
public static class RoleAssigner
{
    /// <summary>
    /// Returns one assignment per member. Detectives have no character; every suspect gets a
    /// unique character, and the suspect holding <see cref="CasePayload.CriminalKey"/> is the
    /// single criminal.
    /// </summary>
    public static IReadOnlyList<AssignedRole> Assign(
        IReadOnlyList<string> memberIds, CasePayload payload, IRandom random)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(random);

        if (memberIds.Count != payload.PlayerCount)
        {
            throw new ArgumentException(
                $"The case expects {payload.PlayerCount} players but {memberIds.Count} were supplied.",
                nameof(memberIds));
        }

        var members = memberIds.ToArray();
        ShuffleItems(members, random);

        var detectiveCount = GameRules.DetectiveCount(members.Length);
        var suspects = members.Skip(detectiveCount).ToArray();
        var characters = payload.Characters.ToArray();
        ShuffleItems(characters, random);

        if (characters.Length != suspects.Length)
        {
            throw new ArgumentException(
                $"The case has {characters.Length} suspects but {suspects.Length} suspect roles.",
                nameof(payload));
        }

        var assignments = new List<AssignedRole>(members.Length);
        for (var index = 0; index < detectiveCount; index++)
        {
            assignments.Add(new AssignedRole(members[index], GameRole.Detective, null, string.Empty));
        }

        for (var index = 0; index < suspects.Length; index++)
        {
            var character = characters[index];
            var isCriminal = string.Equals(character.Key, payload.CriminalKey, StringComparison.Ordinal);
            payload.Scripts.TryGetValue(character.Key, out var script);
            assignments.Add(new AssignedRole(
                suspects[index],
                isCriminal ? GameRole.Criminal : GameRole.Innocent,
                character.Key,
                script ?? string.Empty));
        }

        return assignments;
    }

    private static void ShuffleItems<T>(T[] items, IRandom random)
    {
        for (var index = items.Length - 1; index > 0; index--)
        {
            var swap = random.NextInt(index + 1);
            (items[index], items[swap]) = (items[swap], items[index]);
        }
    }
}
