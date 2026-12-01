using LastClue.Application.Gameplay;
using LastClue.Web.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.Recovery;

public static class RecoveryRegistration
{
    /// <summary>
    /// Registers startup recovery. Call it before the outbox dispatcher and the polling workers
    /// so they can await the recovery gate before their first cycle.
    /// </summary>
    public static IServiceCollection AddGameRecovery(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RecoveryOptions>(configuration.GetSection(RecoveryOptions.SectionName));
        services.AddSingleton<IRecoveryGate, RecoveryGate>();
        services.AddHostedService<RecoveryHostedService>();
        return services;
    }
}
