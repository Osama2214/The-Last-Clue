using LastClue.Application.Cases;
using LastClue.Application.Commands;
using LastClue.Application.GameState;
using LastClue.Application.Gameplay;
using LastClue.Application.Interfaces;
using LastClue.Application.Rooms;
using LastClue.Infrastructure.Cases;
using LastClue.Infrastructure.Gameplay;
using LastClue.Infrastructure.Outbox;
using LastClue.Infrastructure.Rooms;
using LastClue.Infrastructure.Repositories;
using LastClue.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LastClue.Infrastructure;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddScoped<DbSeeder>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<GameCommandRunner>();
        services.AddScoped<GameActionGuard>();
        services.AddScoped<IActionReceiptService, ActionReceiptService>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IRoomRepository, RoomRepository>();
        services.AddScoped<IRoomService, RoomService>();
        services.AddSingleton<IRoomCodeGenerator, RoomCodeGenerator>();
        services.AddSingleton<LobbyPresence>();
        services.AddScoped<LobbySnapshotBuilder>();
        services.AddScoped<ILobbyEventPublisher, LobbyEventPublisher>();
        services.AddScoped<IGameRepository, GameRepository>();
        services.AddScoped<ICaseRepository, CaseRepository>();
        services.AddScoped<IScoreRepository, ScoreRepository>();
        services.AddScoped<IAdminRepository, AdminRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();

        services.AddSingleton<CaseValidator>();
        services.AddSingleton<IRandom, SecureRandom>();
        services.AddSingleton<IStateViewBuilder, StateViewBuilder>();
        services.AddSingleton<ICaseProvider>(services => new SemanticKernelGeminiProvider(
            services.GetService<CaseProviderOptions>() ?? new CaseProviderOptions(),
            services.GetRequiredService<ILogger<SemanticKernelGeminiProvider>>()));
        services.AddScoped<IFallbackCaseSelector, FallbackCaseSelector>();
        services.AddScoped<ICaseLibraryService, CaseLibraryService>();
        services.AddScoped<IStartService, StartService>();
        services.AddScoped<IGenerationJobProcessor, GenerationJobProcessor>();
        services.AddScoped<IActivationService, ActivationService>();
        services.AddScoped<IGameStateService, GameStateService>();
        services.AddScoped<IStatementService, StatementService>();
        services.AddScoped<IQuestionService, QuestionService>();
        services.AddScoped<IAnswerService, AnswerService>();
        services.AddScoped<IClueReleaseService, ClueReleaseService>();
        services.AddScoped<IPhaseTimerProcessor, PhaseTimerProcessor>();
        return services;
    }
}