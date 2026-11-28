using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Workers.Generation;

/// <summary>Registers the generation worker and its configuration.</summary>
public static class GenerationWorkerRegistration
{
    /// <summary>Call this after the infrastructure registrations so the processor is available.</summary>
    public static IServiceCollection AddGenerationWorker(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<GenerationWorkerOptions>(configuration.GetSection("Generation:Worker"));
        services.AddHostedService<GenerationWorker>();
        return services;
    }
}
