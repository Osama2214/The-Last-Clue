using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LastClue.Infrastructure.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

/// <summary>P2-T4-06 and P2-T4-10 — admin routes are admin-only and blocking works end to end.</summary>
public sealed class AdminApiTests(AccountTestDatabase database) : IClassFixture<AccountTestDatabase>
{
    private static readonly (HttpMethod Method, string Path)[] AdminRoutes =
    [
        (HttpMethod.Get, "/api/v1/admin/audit"),
        (HttpMethod.Get, "/api/v1/admin/users"),
        (HttpMethod.Put, "/api/v1/admin/users/someone/block"),
        (HttpMethod.Get, "/api/v1/admin/games"),
        (HttpMethod.Get, "/api/v1/admin/cases"),
        (HttpMethod.Post, "/api/v1/admin/cases"),
        (HttpMethod.Post, $"/api/v1/admin/cases/{Guid.NewGuid()}/versions"),
        (HttpMethod.Post, $"/api/v1/admin/case-versions/{Guid.NewGuid()}/validate"),
        (HttpMethod.Post, $"/api/v1/admin/case-versions/{Guid.NewGuid()}/review"),
        (HttpMethod.Post, $"/api/v1/admin/case-versions/{Guid.NewGuid()}/publish"),
        (HttpMethod.Post, $"/api/v1/admin/case-versions/{Guid.NewGuid()}/retire"),
        (HttpMethod.Get, "/api/v1/admin/settings"),
        (HttpMethod.Put, "/api/v1/admin/settings"),
        (HttpMethod.Post, "/api/v1/admin/cases/bootstrap")
    ];

    [SqlServerFact]
    public async Task A_player_gets_403_on_every_admin_route_and_page()
    {
        using var player = database.CreateClient();
        await RegisterAsync(player, "Plain Player");

        foreach (var (method, path) in AdminRoutes)
        {
            using var response = method == HttpMethod.Get
                ? await player.GetAsync(path)
                : await AccountRequests.WriteAsync(player, method, path, new { });
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} gave {response.StatusCode}");
        }

        foreach (var page in new[] { "/admin/users", "/admin/games", "/admin/cases", "/admin/settings", "/admin/audit" })
        {
            using var response = await player.GetAsync(page);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        }

        using var home = await player.GetAsync("/");
        Assert.DoesNotContain("data-testid=\"nav-admin\"", await home.Content.ReadAsStringAsync());
    }

    [SqlServerFact]
    public async Task An_admin_blocks_a_player_who_then_cannot_sign_in()
    {
        using var target = database.CreateClient();
        var email = await RegisterAsync(target, "Soon Blocked");
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var user = Assert.IsType<AppUser>(
            await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email));

        using var admin = database.CreateClient();
        using (var login = await AccountRequests.PostAsync(admin, "login",
                   new { email = AccountTestDatabase.AdminEmail, password = AccountTestDatabase.Password }))
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using (var block = await AccountRequests.WriteAsync(admin, HttpMethod.Put,
                   $"/api/v1/admin/users/{user.Id}/block", new { blocked = true }))
        {
            Assert.Equal(HttpStatusCode.OK, block.StatusCode);
            var body = await block.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("isBlocked").GetBoolean());
        }

        using var audit = await admin.GetAsync("/api/v1/admin/audit");
        Assert.Contains("user-block", await audit.Content.ReadAsStringAsync());

        using var fresh = database.CreateClient();
        using var denied = await AccountRequests.PostAsync(fresh, "login",
            new { email, password = AccountTestDatabase.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    private static async Task<string> RegisterAsync(HttpClient client, string displayName)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        using var registered = await AccountRequests.PostAsync(client, "register",
            new { email, displayName, password = AccountTestDatabase.Password });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var login = await AccountRequests.PostAsync(client, "login",
            new { email, password = AccountTestDatabase.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return email;
    }
}
