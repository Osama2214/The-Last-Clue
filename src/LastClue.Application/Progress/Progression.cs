namespace LastClue.Application.Progress;

/// <summary>What one player did in one finished game, the input for the XP they earn.</summary>
public sealed record XpInput(
    bool Won,
    int Statements,
    int Questions,
    int Moves,
    int Contradictions,
    int Achievements,
    int SecretAchievements);

/// <summary>One line of an XP award: why it was given and how much.</summary>
public sealed record XpLine(string Code, int Amount);

/// <summary>
/// Experience points. Unlike the score, XP never goes down: every finished game gives some, and
/// taking part (statements, questions, investigation) gives more, so a loss still moves a player on.
/// </summary>
public static class XpRules
{
    public const int Finished = 50;
    public const int Win = 40;
    public const int PerStatement = 5, StatementCap = 15;
    public const int PerQuestion = 4, QuestionCap = 16;
    public const int PerMove = 6, MoveCap = 24;
    public const int PerContradiction = 15, ContradictionCap = 30;
    public const int PerAchievement = 30;
    public const int PerSecretAchievement = 75;

    public static IReadOnlyList<XpLine> Calculate(XpInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var lines = new List<XpLine> { new("finished", Finished) };
        if (input.Won) lines.Add(new("won", Win));
        Add(lines, "statements", input.Statements * PerStatement, StatementCap);
        Add(lines, "questions", input.Questions * PerQuestion, QuestionCap);
        Add(lines, "investigation", input.Moves * PerMove, MoveCap);
        Add(lines, "contradictions", input.Contradictions * PerContradiction, ContradictionCap);
        Add(lines, "achievements", input.Achievements * PerAchievement, int.MaxValue);
        Add(lines, "secrets", input.SecretAchievements * PerSecretAchievement, int.MaxValue);
        return lines;
    }

    private static void Add(List<XpLine> lines, string code, int amount, int cap)
    {
        if (amount > 0) lines.Add(new(code, Math.Min(amount, cap)));
    }
}

/// <summary>Levels from total XP. Each level needs a little more than the one before.</summary>
public static class LevelCurve
{
    public const int MaxLevel = 50;
    private const int FirstStep = 120;
    private const int StepGrowth = 60;

    /// <summary>The total XP at which a level starts. Level 1 starts at 0.</summary>
    public static long StartOf(int level)
    {
        var n = Math.Clamp(level, 1, MaxLevel) - 1L;
        return FirstStep * n + StepGrowth * n * (n - 1) / 2;
    }

    public static int LevelFor(long xp)
    {
        var level = 1;
        while (level < MaxLevel && xp >= StartOf(level + 1)) level++;
        return level;
    }

    /// <summary>The XP where the player's level starts, and where the next one starts (equal at the top).</summary>
    public static (int Level, long Start, long Next) Progress(long xp)
    {
        var level = LevelFor(xp);
        return (level, StartOf(level), level == MaxLevel ? StartOf(level) : StartOf(level + 1));
    }
}

/// <summary>A title a player can show under their name, unlocked by a level or by an achievement.</summary>
public sealed record TitleDefinition(string Code, string Name, int? Level = null, string? AchievementCode = null)
{
    public bool IsUnlocked(int level, IReadOnlySet<string> achievements) =>
        Level is { } needed ? level >= needed : AchievementCode is not null && achievements.Contains(AchievementCode);
}

public static class PlayerTitles
{
    public static readonly IReadOnlyList<TitleDefinition> All =
    [
        new("newcomer", "Newcomer", Level: 1),
        new("street-sleuth", "Street Sleuth", Level: 3),
        new("night-owl", "Night Owl", Level: 5),
        new("case-breaker", "Case Breaker", Level: 8),
        new("shadow-hunter", "Shadow Hunter", Level: 12),
        new("chief-inspector", "Chief Inspector", Level: 16),
        new("living-legend", "Living Legend", Level: 25),
        new("hawk-eye", "The Hawk", AchievementCode: "hawk-eye"),
        new("the-fox", "The Fox", AchievementCode: "the-fox"),
        new("mastermind", "The Mastermind", AchievementCode: "mastermind"),
        new("night-vision", "Night Vision", AchievementCode: "in-the-dark"),
        new("whisperer", "The Whisperer", AchievementCode: "whisper-campaign"),
        new("lie-detector", "Lie Detector", AchievementCode: "lie-detector"),
        new("hidden-talent", "Hidden Talent", AchievementCode: "hidden-talent")
    ];

    public static TitleDefinition? Find(string? code) =>
        code is null ? null : All.FirstOrDefault(title => title.Code == code);
}

/// <summary>Avatars that open at a level. Every other picture is free from the start.</summary>
public static class AvatarUnlocks
{
    public static readonly IReadOnlyDictionary<string, int> Levels = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["chess-knight"] = 2,
        ["revolver"] = 4,
        ["pocket-watch"] = 6,
        ["red-string"] = 8,
        ["black-cat"] = 10,
        ["mask"] = 13,
        ["chess-king"] = 16,
        ["shadow"] = 20
    };

    public static int LevelOf(string key) => Levels.GetValueOrDefault(key, 1);
}
