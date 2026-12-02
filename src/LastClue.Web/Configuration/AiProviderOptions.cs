namespace LastClue.Web.Configuration;

public sealed class AiProviderOptions
{
    public const string SectionName = "AiProvider";
    /// <summary>Gemini (default) or OpenRouter.</summary>
    public string? Provider { get; set; }
    public bool Enabled { get; set; }
    public bool KnownOutage { get; set; }
    public string? ApiKey { get; set; }
    public string? Model { get; set; }

    public string? FallbackReason => !Enabled ? "disabled"
        : KnownOutage ? "known-outage"
        : !IsKnownProvider ? "provider-unknown"
        : string.IsNullOrWhiteSpace(ApiKey) ? "credentials-missing"
        : string.IsNullOrWhiteSpace(Model) ? "model-missing"
        : null;

    private bool IsKnownProvider => string.IsNullOrWhiteSpace(Provider)
        || Provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase)
        || Provider.Equals("OpenRouter", StringComparison.OrdinalIgnoreCase);

    public bool CanAttemptGeneration => FallbackReason is null;
}
