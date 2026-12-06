using LastClue.Application.Accounts;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Accounts;

public static class AccountIdentity
{
    public const string Player = "Player";
    public const string Admin = "Admin";

    public const string ApplicationName = "LastClue";

    /// <param name="keysPath">
    /// Optional folder for data-protection keys. Hosted instances set it to persistent storage so
    /// sign-in cookies survive restarts and redeployments; otherwise the framework default is used.
    /// </param>
    public static IServiceCollection AddAccountIdentity(this IServiceCollection services, string? keysPath = null)
    {
        services.AddIdentity<AppUser, IdentityRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireNonAlphanumeric = false;
        })
        .AddEntityFrameworkStores<AppDbContext>()
        .AddDefaultTokenProviders();

        // A fixed application name keeps keys valid when the content path changes between deployments.
        var dataProtection = services.AddDataProtection().SetApplicationName(ApplicationName);
        if (!string.IsNullOrWhiteSpace(keysPath))
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.Events.OnValidatePrincipal = async context =>
            {
                var signIn = context.HttpContext.RequestServices.GetRequiredService<SignInManager<AppUser>>();
                var user = await signIn.ValidateSecurityStampAsync(context.Principal);
                if (user is { IsBlocked: false })
                    return;

                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            };
        });

        services.AddScoped<IAuthService, IdentityAuthService>();
        services.AddScoped<IAccountProfileService, AccountProfileService>();
        services.AddScoped<IdentitySeeder>();
        return services;
    }
}
