using Auth.Api.Hosting.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>Registers JWT bearer authentication and the authorization policies.</summary>
internal static class AuthenticationSetup
{
    public static IServiceCollection AddAuthJwtAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureJwtBearerOptions>();
        services.AddAuthorization(AuthPolicies.Configure);

        // Reads the caller's current roles (scoped: it uses the request's database context).
        services.AddScoped<IAuthorizationHandler, CurrentRoleAuthorizationHandler>();

        // Audits the calls that authorization forbids on the role management endpoints (1504), then answers as before.
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuditingAuthorizationResultHandler>();

        return services;
    }
}
