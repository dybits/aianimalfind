using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting;

/// <summary>The session cookie, the Admin and Moderator policies and the antiforgery setup (design sections 2.2 and 7.2).</summary>
internal static class SessionAuthenticationExtensions
{
    public static IServiceCollection AddSessionAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IConfigureOptions<CookieAuthenticationOptions>, SessionCookieSetup>();
        services.AddTransient<SessionCookieEvents>();
        services.AddSingleton<SessionTicketFactory>();
        // The state must stay a singleton: one refresh per session across requests (BR-4); a scoped state would refresh twice and Auth would revoke the session.
        services.AddSingleton<SessionRefreshState>();
        services.AddScoped<ISessionRefreshCoordinator, SessionRefreshCoordinator>();
        services.AddScoped<ISessionVerificationRefresh, SessionVerificationRefresh>();
        services.AddScoped<ISignInService, SignInService>();
        services.AddScoped<RedirectManager>();

        services.AddAuthentication(SessionCookie.Scheme).AddCookie(SessionCookie.Scheme);

        // The Admin and Moderator policies only decide what the UI shows (BR-7): Auth checks the current roles on every API call.
        services.AddAuthorizationBuilder()
            .AddPolicy(SessionCookie.AdminPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(SessionCookie.AdminRole))
            .AddPolicy(SessionCookie.ModeratorPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(SessionCookie.ModeratorRole, SessionCookie.AdminRole));

        services.AddCascadingAuthenticationState();

        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = SessionCookie.AntiforgeryCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.HeaderName = SessionCookie.AntiforgeryHeaderName;
        });

        return services;
    }
}
