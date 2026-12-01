namespace LastClue.Web.Configuration;

/// <summary>Startup recovery settings. Recovery runs once before any worker starts.</summary>
public sealed class RecoveryOptions
{
    public const string SectionName = "Recovery";

    /// <summary>False only in dedicated test hosts that do not use a database.</summary>
    public bool Enabled { get; set; } = true;
}
