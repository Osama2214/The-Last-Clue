using LastClue.Web.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.Realtime;

public static class OutboxRegistration
{
    /// <summary>
    /// Registers the outbox event dispatcher and its supporting services.
    /// Call it after AddSignalR; the dispatcher resolves IHubContext&lt;GameHub&gt; at runtime.
    /// </summary>
    public static IServiceCollection AddOutboxDispatcher(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OutboxDispatcherOptions>(configuration.GetSection("Outbox:Dispatcher"));
        services.AddSingleton<OutboxEventFactory>();
        services.AddScoped<OutboxBatchProcessor>();
        services.AddHostedService<OutboxDispatcher>();
        return services;
    }
}
