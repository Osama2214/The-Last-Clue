using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using LastClue.Application.Cases;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.Google;
using Microsoft.SemanticKernel.Connectors.OpenAI;

namespace LastClue.Infrastructure.Cases;

/// <summary>Configuration for the case provider. Values come from the host's AiProvider section.</summary>
public sealed record CaseProviderOptions
{
    /// <summary>Google Gemini, the default.</summary>
    public const string Gemini = "Gemini";

    /// <summary>OpenRouter's OpenAI-compatible API; the model is an OpenRouter id such as google/gemini-2.5-flash.</summary>
    public const string OpenRouter = "OpenRouter";

    public static readonly Uri OpenRouterEndpoint = new("https://openrouter.ai/api/v1");

    /// <summary>Gemini (default) or OpenRouter.</summary>
    public string? Provider { get; init; }
    public bool Enabled { get; init; }
    public bool KnownOutage { get; init; }
    public string? ApiKey { get; init; }
    public string? Model { get; init; }
}

/// <summary>
/// Semantic Kernel adapter behind <see cref="ICaseProvider"/>: Google Gemini directly, or any
/// model through OpenRouter's OpenAI-compatible API.
/// The request body contains only fictional case instructions, the language and the player
/// count. The API key is sent by the provider transport and is never logged.
/// </summary>
public sealed class SemanticKernelGeminiProvider : ICaseProvider
{
    private static readonly string PromptTemplate = LoadPromptTemplate();

    private readonly CaseProviderOptions _options;
    private readonly ILogger<SemanticKernelGeminiProvider> _logger;
    private readonly HttpClient? _httpClient;
    private readonly Lazy<Kernel> _kernel;

    public SemanticKernelGeminiProvider(
        CaseProviderOptions options,
        ILogger<SemanticKernelGeminiProvider> logger,
        HttpMessageHandler? handler = null)
    {
        _options = options;
        _logger = logger;
        if (handler is not null)
        {
            _httpClient = new HttpClient(handler, disposeHandler: false)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        _kernel = new Lazy<Kernel>(BuildKernel, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public async Task<ProviderResult> GenerateAsync(CaseRequest request, CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogDebug("Case generation is disabled by configuration.");
            return ProviderResult.Fail(ProviderFailureKind.Outage, "disabled");
        }

        if (_options.KnownOutage)
        {
            _logger.LogDebug("Case generation is skipping AI because a known outage is configured.");
            return ProviderResult.Fail(ProviderFailureKind.Outage, "known-outage");
        }

        if (!string.IsNullOrWhiteSpace(_options.Provider) && !UsesOpenRouter
            && !string.Equals(_options.Provider, CaseProviderOptions.Gemini, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Case generation is skipping AI because the configured provider is not supported.");
            return ProviderResult.Fail(ProviderFailureKind.Outage, "provider-unknown");
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey) || string.IsNullOrWhiteSpace(_options.Model))
        {
            _logger.LogDebug("Case generation is skipping AI because provider credentials or the model are missing.");
            return ProviderResult.Fail(ProviderFailureKind.Outage, "credentials-missing");
        }

        var detectiveCount = CaseRules.DetectiveCount(request.PlayerCount);
        var suspectCount = CaseRules.SuspectCount(request.PlayerCount);
        var languageInstruction = request.Language == "ar"
            ? "Write every player-facing text in Egyptian colloquial Arabic (العامية المصرية), not Modern Standard Arabic. Keep keys in Latin script."
            : "Write every player-facing text in clear English.";
        var seed = CaseSeeds.Pick(Random.Shared);
        var prompt = PromptTemplate
            .Replace("%%SETTING%%", seed.Setting, StringComparison.Ordinal)
            .Replace("%%CRIME%%", seed.Crime, StringComparison.Ordinal)
            .Replace("%%MOTIVE%%", seed.Motive, StringComparison.Ordinal)
            .Replace("%%TWIST%%", seed.Twist, StringComparison.Ordinal)
            .Replace("%%MIN_CLUES%%", (request.PlayerCount + 3).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%%LANGUAGE%%", request.Language, StringComparison.Ordinal)
            .Replace("%%PLAYER_COUNT%%", request.PlayerCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%%DETECTIVE_COUNT%%", detectiveCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%%SUSPECT_COUNT%%", suspectCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%%LANGUAGE_INSTRUCTION%%", languageInstruction, StringComparison.Ordinal);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var chat = _kernel.Value.GetRequiredService<IChatCompletionService>();
            var history = new ChatHistory();
            history.AddUserMessage(prompt);
            if (request.IsRepair)
            {
                // The previous case and what is wrong with it: fix it, keep the rest of the story.
                history.AddAssistantMessage(request.PreviousJson!);
                history.AddUserMessage(RepairMessage(request.Problems!));
            }

            var result = await chat.GetChatMessageContentAsync(history, ExecutionSettings(), cancellationToken: cancellationToken);
            var content = result.Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                _logger.LogWarning("The AI provider returned an empty case response after {ElapsedMs} ms.", stopwatch.ElapsedMilliseconds);
                return ProviderResult.Fail(ProviderFailureKind.InvalidOutput, "empty-response");
            }

            var json = ExtractJson(content);
            using var document = JsonDocument.Parse(json);
            return ProviderResult.Ok(json);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("The AI provider call was cancelled after {ElapsedMs} ms.", stopwatch.ElapsedMilliseconds);
            return ProviderResult.Fail(ProviderFailureKind.Timeout,
                cancellationToken.IsCancellationRequested ? "deadline" : "client-timeout");
        }
        catch (HttpRequestException exception)
        {
            var failure = exception.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => ProviderFailureKind.Quota,
                >= HttpStatusCode.InternalServerError => ProviderFailureKind.Outage,
                _ => ProviderFailureKind.Outage
            };
            _logger.LogWarning("The AI provider request failed with {Failure} after {ElapsedMs} ms.",
                failure, stopwatch.ElapsedMilliseconds);
            return ProviderResult.Fail(failure, exception.StatusCode?.ToString());
        }
        catch (JsonException)
        {
            _logger.LogWarning("The AI provider returned invalid JSON after {ElapsedMs} ms.", stopwatch.ElapsedMilliseconds);
            return ProviderResult.Fail(ProviderFailureKind.InvalidOutput, "invalid-json");
        }
        catch (Exception exception)
        {
            // Some provider clients wrap the HTTP failure in their own exception type. Read
            // the status without logging the message, which can echo prompt content.
            var status = StatusOf(exception);
            var failure = status switch
            {
                HttpStatusCode.TooManyRequests => ProviderFailureKind.Quota,
                >= HttpStatusCode.InternalServerError => ProviderFailureKind.Outage,
                _ => ProviderFailureKind.Outage
            };
            _logger.LogWarning("The AI provider call failed with {ExceptionType} and status {Status} after {ElapsedMs} ms.",
                exception.GetType().Name, status?.ToString() ?? "none", stopwatch.ElapsedMilliseconds);
            return ProviderResult.Fail(failure, exception.GetType().Name);
        }
    }

    internal static string RepairMessage(IReadOnlyList<string> problems) =>
        "That case cannot be used yet. Fix every problem below, keep the same story, characters and keys "
        + "where you can, and return the complete corrected JSON object only.\n- "
        + string.Join("\n- ", problems.Take(20));

    private static HttpStatusCode? StatusOf(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException http && http.StatusCode is { } status)
                return status;

            var property = current.GetType().GetProperty("StatusCode");
            if (property?.GetValue(current) is HttpStatusCode code)
                return code;
        }

        return null;
    }

    private bool UsesOpenRouter =>
        string.Equals(_options.Provider, CaseProviderOptions.OpenRouter, StringComparison.OrdinalIgnoreCase);

    // OpenRouter is asked for a JSON object; Gemini keeps its default settings.
    private PromptExecutionSettings? ExecutionSettings() =>
        UsesOpenRouter ? new OpenAIPromptExecutionSettings { ResponseFormat = "json_object" } : null;

    private Kernel BuildKernel()
    {
        var builder = Kernel.CreateBuilder();
        if (UsesOpenRouter)
        {
#pragma warning disable SKEXP0010 // A custom endpoint is how OpenRouter is reached.
            builder.AddOpenAIChatCompletion(
                _options.Model!,
                CaseProviderOptions.OpenRouterEndpoint,
                _options.ApiKey!,
                httpClient: _httpClient);
#pragma warning restore SKEXP0010
            return builder.Build();
        }

        builder.AddGoogleAIGeminiChatCompletion(
            _options.Model!,
            _options.ApiKey!,
            GoogleAIVersion.V1_Beta,
            serviceId: null,
            httpClient: _httpClient);
        return builder.Build();
    }

    private static string ExtractJson(string content)
    {
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        return start >= 0 && end > start ? content[start..(end + 1)] : content;
    }

    private static string LoadPromptTemplate()
    {
        var assembly = typeof(SemanticKernelGeminiProvider).Assembly;
        var name = assembly.GetManifestResourceNames()
            .SingleOrDefault(resource => resource.EndsWith("case-generation.txt", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("The case-generation prompt template is missing.");

        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("The case-generation prompt template is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
