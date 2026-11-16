using LastClue.Web.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.Realtime;

public static class LobbyPresenceRegistration
{
    /// <summary>
    /// Registers the lobby presence watcher (P1-T4-07). Call it after
    /// AddOutboxDispatcher; the watcher only writes outbox rows - delivery is the
    /// dispatcher's job.
    /// </summary>
    public static IServiceCollection AddLobbyPresenceWatcher(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LobbyPresenceWatcherOptions>(configuration.GetSection("Lobby:PresenceWatcher"));
        services.AddHostedService<LobbyPresenceWatcher>();
        return services;
    }
}
