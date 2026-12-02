using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;

namespace LastClue.Web.IntegrationTests;

// ============================================================================
// P1-T4-09 shared test infrastructure for the room/hub/outbox suites.
//
// - TestLobbyView / TestLobbyMember: the LobbyView response shape used by
//   RoomApiTests (proven by RoomTests: roomId, code, host, stateVersion,
//   members[].userId/isReady) and by the event payloads.
// - TestOutboxEnvelope / TestLobbyPayload: the realtime wire contract, mirroring
//   OutboxEventEnvelope and LobbyUpdatedDto from P1-T4-06/07 with their pinned
//   JSON names.
// - HubTestSession: a signed-in player whose cookies are kept in plain sight so
//   they can be replayed on the WebSocket upgrade of a SignalR .NET client.
// - LobbyEventCollector: thread-safe LobbyUpdated collector with wait helpers.
// ============================================================================

internal sealed record TestLobbyView(
    Guid RoomId,
    string? Code,
    string? Host,
    long? StateVersion,
    List<TestLobbyMember>? Members);

internal sealed record TestLobbyMember(
    [property: JsonPropertyName("userId")] string? UserId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("avatarSeed")] string? AvatarSeed,
    [property: JsonPropertyName("isReady")] bool IsReady,
    [property: JsonPropertyName("isConnected")] bool IsConnected);

/// <summary>The realtime envelope delivered as the single argument of a hub method named after the event type.</summary>
internal sealed record TestOutboxEnvelope(
    [property: JsonPropertyName("eventId")] string? EventId,
    [property: JsonPropertyName("roomId")] Guid? RoomId,
    [property: JsonPropertyName("gameId")] Guid? GameId,
    [property: JsonPropertyName("stateVersion")] long StateVersion,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("serverUtc")] DateTime ServerUtc,
    [property: JsonPropertyName("payload")] TestLobbyPayload? Payload);

/// <summary>The LobbyUpdated payload: a full lobby snapshot (P1-T4-07).</summary>
internal sealed record TestLobbyPayload(
    [property: JsonPropertyName("roomId")] Guid? RoomId,
    [property: JsonPropertyName("hostUserId")] string? HostUserId,
    [property: JsonPropertyName("members")] List<TestLobbyMember>? Members,
    [property: JsonPropertyName("version")] long Version);

/// <summary>
/// A signed-in player backed by a hand-rolled cookie jar. The .NET SignalR client
/// cannot reuse WebApplicationFactory cookie handling on the WebSocket upgrade, so
/// this session keeps every cookie as a plain name/value pair and replays them on
/// both HTTP writes and the WebSocket connect. The antiforgery token is refreshed
/// after login, exactly like the browser flow (a fresh page after login gets a
/// token for the authenticated user).
/// </summary>
internal sealed class HubTestSession : IDisposable
{
    // The meta tag name in _Layout; several conventional names are accepted.
    private static readonly string[] AntiforgeryMetaNames =
        ["csrf-token", "RequestVerificationToken", "_csrf", "antiforgery-token"];

    private readonly TestServer _server;
    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);
    private string? _antiforgeryToken;

    private HubTestSession(TestServer server)
    {
        _server = server;
        _http = new HttpClient(server.CreateHandler())
        {
            BaseAddress = server.BaseAddress
        };
    }

    /// <summary>Registers and signs in a fresh player, mirroring what the register/login pages do through auth.js.</summary>
    public static async Task<HubTestSession> CreateAsync(TestServer server, string displayName)
    {
        var session = new HubTestSession(server);
        try
        {
            // Bootstrap: antiforgery cookie + token from the home page.
            using var home = await session.SendAsync(HttpMethod.Get, "/");
            Assert.True(home.IsSuccessStatusCode, $"GET / failed: {home.StatusCode}");
            session.StoreCookies(home);
            session._antiforgeryToken = ExtractAntiforgeryToken(await home.Content.ReadAsStringAsync());

            var email = $"hub-{Guid.NewGuid():N}@example.test";
            using var register = await session.SendAsync(
                HttpMethod.Post, "/api/v1/auth/register",
                new { email, password = AccountTestDatabase.Password, displayName },
                session._antiforgeryToken);
            Assert.True(register.IsSuccessStatusCode,
                $"Register failed ({register.StatusCode}): {await register.Content.ReadAsStringAsync()}");
            session.StoreCookies(register);

            await session.SignInAsync(email, AccountTestDatabase.Password);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>Signs in an account that already exists (for example one created by a test fixture).</summary>
    public static async Task<HubTestSession> SignInAsync(TestServer server, string email, string password)
    {
        var session = new HubTestSession(server);
        try
        {
            await session.SignInAsync(email, password);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private async Task SignInAsync(string email, string password)
    {
        using var home = await SendAsync(HttpMethod.Get, "/");
        Assert.True(home.IsSuccessStatusCode, $"GET / failed: {home.StatusCode}");
        StoreCookies(home);
        _antiforgeryToken = ExtractAntiforgeryToken(await home.Content.ReadAsStringAsync());

        using var login = await SendAsync(
            HttpMethod.Post, "/api/v1/auth/login",
            new { email, password },
            _antiforgeryToken);
        Assert.True(login.IsSuccessStatusCode,
            $"Login failed ({login.StatusCode}): {await login.Content.ReadAsStringAsync()}");
        StoreCookies(login);

        // Refresh the token now that the request is authenticated.
        using var refreshed = await SendAsync(HttpMethod.Get, "/");
        Assert.True(refreshed.IsSuccessStatusCode, $"GET / after login failed: {refreshed.StatusCode}");
        StoreCookies(refreshed);
        _antiforgeryToken =
            ExtractAntiforgeryToken(await refreshed.Content.ReadAsStringAsync())
            ?? _antiforgeryToken;
    }

    public void Dispose() => _http.Dispose();

    // ---- Room API helpers (same contracts as AccountRequests/RoomTests) ----

    public async Task<TestLobbyView> CreateRoomAsync(string language = "en")
    {
        using var response = await SendAsync(
            HttpMethod.Post, "/api/v1/rooms", new { language }, _antiforgeryToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var view = await response.Content.ReadFromJsonAsync<TestLobbyView>();
        Assert.NotNull(view);
        Assert.NotEqual(Guid.Empty, view!.RoomId);
        Assert.False(string.IsNullOrWhiteSpace(view.Code));
        return view;
    }

    public async Task<TestLobbyView> JoinAsync(string code)
    {
        using var response = await SendAsync(
            HttpMethod.Post, "/api/v1/rooms/join", new { code }, _antiforgeryToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TestLobbyView>())!;
    }

    public async Task ReadyAsync(Guid roomId, bool isReady)
    {
        using var response = await SendAsync(
            HttpMethod.Put, $"/api/v1/rooms/{roomId:D}/ready", new { isReady }, _antiforgeryToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- Realtime ----

    /// <summary>Builds a hub connection wired to the in-memory TestServer (no real socket).</summary>
    public HubConnection ConnectHub() => BuildConnection(_server, _cookies);

    /// <summary>
    /// Direct WebSocket connection to the WebApplicationFactory's TestServer: the
    /// .NET client skips negotiation and its WebSocketFactory delegates to the
    /// TestServer's WebSocketClient. The session cookies, a same-origin Origin
    /// header and the JSON hub subprotocol are applied to the upgrade request.
    /// </summary>
    internal static HubConnection BuildConnection(TestServer server, IReadOnlyDictionary<string, string>? cookies)
    {
        var webSockets = server.CreateWebSocketClient();
        webSockets.SubProtocols.Add("v1.json");
        webSockets.ConfigureRequest = request =>
        {
            // The .NET client, unlike a browser, sends no Origin: declare the
            // request's own origin explicitly so the same-origin guard passes.
            request.Headers["Origin"] = server.BaseAddress.GetLeftPart(UriPartial.Authority);

            // TestServer's WebSocketClient has no cookie jar: replay the
            // session cookies as a plain Cookie header.
            if (cookies is { Count: > 0 })
            {
                request.Headers["Cookie"] =
                    string.Join("; ", cookies.Select(pair => $"{pair.Key}={pair.Value}"));
            }
        };

        var hubUri = new Uri(server.BaseAddress, "/hubs/game");
        return new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                // The first factory parameter is discarded on purpose so the lambda
                // compiles against any SignalR client version (its type changed
                // across releases); the TestServer URI is used directly instead.
                options.WebSocketFactory = async (_, cancellationToken) =>
                    await webSockets.ConnectAsync(hubUri, cancellationToken);
            })
            .Build();
    }

    // ---- Plumbing ----

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, string? antiforgeryToken = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(_server.BaseAddress, path));
        if (_cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie",
                string.Join("; ", _cookies.Select(pair => $"{pair.Key}={pair.Value}")));
        }
        if (!string.IsNullOrEmpty(antiforgeryToken))
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", antiforgeryToken);
        }
        if (body is not null)
        {
            request.Content = new StringContent(
                JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }
        return await _http.SendAsync(request);
    }

    private void StoreCookies(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return;
        }

        foreach (var cookie in setCookies)
        {
            var pair = cookie.Split(';', 2)[0];
            var separator = pair.IndexOf('=');
            if (separator > 0)
            {
                _cookies[pair[..separator].Trim()] = pair[(separator + 1)..].Trim();
            }
        }
    }

    /// <summary>Finds the antiforgery token in the layout's meta tag, regardless of which conventional name is used.</summary>
    private static string? ExtractAntiforgeryToken(string html)
    {
        foreach (Match tag in Regex.Matches(html, "<meta\\b[^>]*>", RegexOptions.IgnoreCase))
        {
            string? name = null;
            string? content = null;
            foreach (Match attribute in Regex.Matches(tag.Value, "([a-zA-Z-]+)\\s*=\\s*[\"']([^\"']*)[\"']"))
            {
                if (attribute.Groups[1].Value.Equals("name", StringComparison.OrdinalIgnoreCase))
                {
                    name = attribute.Groups[2].Value;
                }
                if (attribute.Groups[1].Value.Equals("content", StringComparison.OrdinalIgnoreCase))
                {
                    content = attribute.Groups[2].Value;
                }
            }
            if (name is not null && AntiforgeryMetaNames.Contains(name) && !string.IsNullOrEmpty(content))
            {
                return System.Net.WebUtility.HtmlDecode(content);
            }
        }
        return null;
    }
}

/// <summary>Thread-safe collector for LobbyUpdated envelopes with wait helpers.</summary>
internal sealed class LobbyEventCollector : IDisposable
{
    private readonly HubConnection _connection;
    private readonly List<TestOutboxEnvelope> _events = [];
    private readonly object _gate = new();

    public LobbyEventCollector(HubConnection connection)
    {
        _connection = connection;
        _connection.On<TestOutboxEnvelope>("LobbyUpdated", envelope =>
        {
            lock (_gate)
            {
                _events.Add(envelope);
            }
        });
    }

    public int Count
    {
        get { lock (_gate) return _events.Count; }
    }

    public List<TestOutboxEnvelope> Snapshot()
    {
        lock (_gate) return [.. _events];
    }

    public async Task<TestOutboxEnvelope> WaitForAsync(
        Func<TestOutboxEnvelope, bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            TestOutboxEnvelope? found;
            lock (_gate)
            {
                found = _events.FirstOrDefault(predicate);
            }
            if (found is not null)
            {
                return found;
            }
            await Task.Delay(100);
        }
        throw new TimeoutException(
            "The expected LobbyUpdated event did not arrive. Received so far: " + Describe());
    }

    /// <summary>Returns once no new event has arrived for <paramref name="quiet"/>.</summary>
    public async Task WaitForQuietAsync(TimeSpan quiet, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var lastCount = -1;
        var lastChange = DateTime.UtcNow;
        while (DateTime.UtcNow < deadline)
        {
            if (Count != lastCount)
            {
                lastCount = Count;
                lastChange = DateTime.UtcNow;
            }
            else if (DateTime.UtcNow - lastChange >= quiet)
            {
                return;
            }
            await Task.Delay(150);
        }
        throw new TimeoutException("Events kept arriving. Received so far: " + Describe());
    }

    public void Dispose() => _connection.Remove("LobbyUpdated");

    private string Describe()
    {
        lock (_gate)
        {
            return _events.Count == 0
                ? "(none)"
                : string.Join(", ", _events.Select(envelope => $"{envelope.EventId}@v{envelope.StateVersion}"));
        }
    }
}
