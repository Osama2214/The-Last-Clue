namespace LastClue.UI.Tests;

/// <summary>Skips a browser test when the disposable SQL Server connection is not configured.</summary>
public sealed class BrowserFactAttribute : FactAttribute
{
    public BrowserFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BrowserApplication.ConnectionVariable)))
            Skip = $"Set {BrowserApplication.ConnectionVariable} to run this test.";
    }
}
