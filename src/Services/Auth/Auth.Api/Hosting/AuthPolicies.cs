using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Auth.Api.Hosting;

/// <summary>
/// Authorization policies. <see cref="Authenticated"/> is used by logout and who-am-I; the role policies exist for
/// later features and are used by no endpoint yet (US-9).
/// </summary>
internal static class AuthPolicies
{
    /// <summary>A caller with a valid access token.</summary>
    public const string Authenticated = "Authenticated";

    /// <summary>A caller with the Moderator role.</summary>
    public const string Moderator = "Moderator";

    /// <summary>A caller with the Admin role.</summary>
    public const string Admin = "Admin";

    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Authenticated, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser());
        options.AddPolicy(Moderator, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireRole(RoleNames.Moderator));
        options.AddPolicy(Admin, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireRole(RoleNames.Admin));
    }
}
