using System.Net;
using System.Text.Json;
using LastClue.Application.Cases;
using LastClue.Infrastructure.Cases;
using Microsoft.Extensions.Logging.Abstractions;

namespace LastClue.Infrastructure.Tests;

public sealed class SemanticKernelGeminiProviderTests
{
    [Fact]
    public async Task A_valid_response_returns_the_case_json_and_sends_no_private_data()
    {
        var handler = new CapturingHandler { Respond = _ => GeminiResponse(ValidCaseJson(4, "en")) };
        var provider = new SemanticKernelGeminiProvider(
            Options(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("en", JsonDocument.Parse(result.Json!).RootElement.GetProperty("language").GetString());
        Assert.NotNull(handler.Body);
        Assert.Contains("en", handler.Body, StringComparison.Ordinal);
        Assert.Contains("4", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret@example.test", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Display Name", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("This is a private player message.", handler.Body, StringComparison.Ordinal);
        Assert.NotNull(handler.Request);
        Assert.Equal("https", handler.Request.RequestUri!.Scheme);
    }

    [Fact]
    public async Task A_known_outage_skips_the_provider_call()
    {
        var handler = new CapturingHandler { Respond = _ => GeminiResponse(ValidCaseJson(4, "en")) };
        var provider = new SemanticKernelGeminiProvider(
            Options() with { KnownOutage = true }, NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ProviderFailureKind.Outage, result.Failure);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task A_disabled_provider_returns_outage()
    {
        var provider = new SemanticKernelGeminiProvider(
            Options() with { Enabled = false }, NullLogger<SemanticKernelGeminiProvider>.Instance);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.Outage, result.Failure);
    }

    [Fact]
    public async Task Missing_credentials_return_outage()
    {
        var provider = new SemanticKernelGeminiProvider(
            Options() with { ApiKey = null }, NullLogger<SemanticKernelGeminiProvider>.Instance);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.Outage, result.Failure);
    }

    [Fact]
    public async Task A_quota_response_is_mapped_to_quota()
    {
        var handler = new CapturingHandler
        {
            Respond = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":{\"code\":429}}")
            }
        };
        var provider = new SemanticKernelGeminiProvider(
            Options(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.Quota, result.Failure);
    }

    [Fact]
    public async Task A_server_error_is_mapped_to_outage()
    {
        var handler = new CapturingHandler
        {
            Respond = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("{\"error\":{\"code\":500}}")
            }
        };
        var provider = new SemanticKernelGeminiProvider(
            Options(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.Outage, result.Failure);
    }

    [Fact]
    public async Task Invalid_provider_json_is_mapped_to_invalid_output()
    {
        var handler = new CapturingHandler { Respond = _ => GeminiResponse("not json") };
        var provider = new SemanticKernelGeminiProvider(
            Options(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.InvalidOutput, result.Failure);
    }

    [Fact]
    public async Task A_cancelled_call_is_mapped_to_timeout()
    {
        var handler = new CapturingHandler
        {
            HoldForever = true,
            Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"candidates\":[]}")
            }
        };
        var provider = new SemanticKernelGeminiProvider(
            Options(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var result = await provider.GenerateAsync(new CaseRequest("en", 4), cancellation.Token);

        Assert.False(result.Success);
        Assert.True(result.Failure is ProviderFailureKind.Timeout or ProviderFailureKind.InvalidOutput);
    }

    [Fact]
    public async Task OpenRouter_sends_an_openai_style_json_request_and_returns_the_case()
    {
        var handler = new CapturingHandler { Respond = _ => OpenRouterResponse(ValidCaseJson(5, "ar")) };
        var provider = new SemanticKernelGeminiProvider(
            OpenRouterOptions(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("ar", 5), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("ar", JsonDocument.Parse(result.Json!).RootElement.GetProperty("language").GetString());
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.Request.Headers.Authorization?.Scheme);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("google/gemini-2.5-flash", body.RootElement.GetProperty("model").GetString());
        Assert.Equal("json_object", body.RootElement.GetProperty("response_format").GetProperty("type").GetString());
        Assert.DoesNotContain("test-key", handler.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, ProviderFailureKind.Quota)]
    [InlineData(HttpStatusCode.InternalServerError, ProviderFailureKind.Outage)]
    [InlineData(HttpStatusCode.Unauthorized, ProviderFailureKind.Outage)]
    public async Task OpenRouter_errors_are_mapped(HttpStatusCode status, ProviderFailureKind expected)
    {
        var handler = new CapturingHandler
        {
            Respond = _ => new HttpResponseMessage(status)
            {
                Content = new StringContent("{\"error\":{\"message\":\"failed\",\"code\":" + (int)status + "}}")
            }
        };
        var provider = new SemanticKernelGeminiProvider(
            OpenRouterOptions(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(expected, result.Failure);
    }

    [Fact]
    public async Task OpenRouter_invalid_json_is_mapped_to_invalid_output()
    {
        var handler = new CapturingHandler { Respond = _ => OpenRouterResponse("not json") };
        var provider = new SemanticKernelGeminiProvider(
            OpenRouterOptions(), NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.InvalidOutput, result.Failure);
    }

    [Fact]
    public async Task An_unknown_provider_skips_the_call()
    {
        var handler = new CapturingHandler { Respond = _ => OpenRouterResponse(ValidCaseJson(4, "en")) };
        var provider = new SemanticKernelGeminiProvider(
            Options() with { Provider = "Other" }, NullLogger<SemanticKernelGeminiProvider>.Instance, handler);

        var result = await provider.GenerateAsync(new CaseRequest("en", 4), CancellationToken.None);

        Assert.Equal(ProviderFailureKind.Outage, result.Failure);
        Assert.Null(handler.Request);
    }

    private static CaseProviderOptions OpenRouterOptions() => Options() with
    {
        Provider = CaseProviderOptions.OpenRouter,
        Model = "google/gemini-2.5-flash"
    };

    private static HttpResponseMessage OpenRouterResponse(string text)
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = "gen-test",
            @object = "chat.completion",
            created = 1_700_000_000,
            model = "google/gemini-2.5-flash",
            choices = new[]
            {
                new { index = 0, message = new { role = "assistant", content = text }, finish_reason = "stop" }
            },
            usage = new { prompt_tokens = 10, completion_tokens = 10, total_tokens = 20 }
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
        };
    }

    private static CaseProviderOptions Options() => new()
    {
        Enabled = true,
        KnownOutage = false,
        ApiKey = "test-key",
        Model = "gemini-test"
    };

    private static HttpResponseMessage GeminiResponse(string text)
    {
        var payload = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new { parts = new[] { new { text } }, role = "model" },
                    finishReason = "STOP"
                }
            }
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
        };
    }

    private static string ValidCaseJson(int playerCount, string language)
    {
        var suspectCount = CaseRules.SuspectCount(playerCount);
        var characters = Enumerable.Range(1, suspectCount)
            .Select(index => new
            {
                key = index == 1 ? "criminal" : "suspect-" + index,
                name = "Name " + index,
                roleDescription = "Role " + index
            })
            .ToArray();
        var scripts = characters.ToDictionary(character => character.key, character => "Script " + character.key);
        var payload = new
        {
            language,
            playerCount,
            briefing = "Briefing",
            characters,
            criminalKey = "criminal",
            scripts,
            timeline = new[] { new { time = "08:00", @event = "Event" } },
            solution = "Solution",
            clues = new[]
            {
                new { key = "clue-1", round = 1, audience = "Public", body = "Body 1" },
                new { key = "clue-2", round = 2, audience = "Detectives", body = "Body 2" },
                new { key = "clue-3", round = 3, audience = "Public", body = "Body 3" }
            }
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; init; } =
            _ => new HttpResponseMessage(HttpStatusCode.OK);
        public bool HoldForever { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (HoldForever)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            return Respond(request);
        }
    }
}
