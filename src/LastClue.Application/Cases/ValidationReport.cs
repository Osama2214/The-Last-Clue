namespace LastClue.Application.Cases;

/// <summary>One validation problem with a stable code, a JSON path and a public message.</summary>
public sealed record ValidationIssue(string Code, string Path, string Message);

/// <summary>The structured result of validating a case payload.</summary>
public sealed record ValidationReport(bool IsValid, IReadOnlyList<ValidationIssue> Issues)
{
    /// <summary>An empty, valid report.</summary>
    public static ValidationReport Valid() => new(true, []);

    /// <summary>Builds an invalid report from the supplied issues.</summary>
    public static ValidationReport Invalid(IEnumerable<ValidationIssue> issues) =>
        new(false, issues.ToArray());

    /// <summary>Builds an invalid report with a single root issue.</summary>
    public static ValidationReport Invalid(string code, string message) =>
        new(false, [new ValidationIssue(code, "$", message)]);

    /// <summary>Builds an invalid report with a single issue at a specific JSON path.</summary>
    public static ValidationReport Invalid(string code, string path, string message) =>
        new(false, [new ValidationIssue(code, path, message)]);
}
