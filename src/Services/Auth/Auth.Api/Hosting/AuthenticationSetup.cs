using Microsoft.AspNetCore.Authentication.JwtBearer;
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

        return services;
    }
}
