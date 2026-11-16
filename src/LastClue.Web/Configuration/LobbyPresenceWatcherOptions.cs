namespace LastClue.Web.Configuration;

/// <summary>
/// Switch for the lobby presence watcher. Defaults to enabled; tests that drive the
/// publisher directly disable it through the "Lobby:PresenceWatcher" configuration
/// section so exactly one component publishes per presence flip.
/// </summary>
public sealed class LobbyPresenceWatcherOptions
{
    public bool Enabled { get; set; } = true;
}
