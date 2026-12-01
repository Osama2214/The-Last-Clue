using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Workers.Gameplay;

/// <summary>Registers the phase-timer worker and its configuration.</summary>
public static class PhaseTimerWorkerRegistration
{
    /// <summary>Call this after the infrastructure registrations so the processor is available.</summary>
    public static IServiceCollection AddPhaseTimerWorker(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PhaseTimerWorkerOptions>(configuration.GetSection("Gameplay:PhaseTimer"));
        services.AddHostedService<PhaseTimerWorker>();
        return services;
    }
}
