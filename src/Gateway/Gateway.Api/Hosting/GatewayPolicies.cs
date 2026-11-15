using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Gateway.Api.Hosting;

/// <summary>
/// The authorization policies a route may name in the <c>ReverseProxy</c> configuration. They are the coarse check at the edge:
/// "is there a valid access token" and "does it name the role". The services behind the gateway keep their own, finer rules
/// (owner checks, the live staff check, e-mail verification), so the gateway never is the only guard.
/// </summary>
internal static class GatewayPolicies
{
    /// <summary>Reserved by the proxy: the route is open to callers without a token (the service decides what they see).</summary>
    public const string Anonymous = "anonymous";

    /// <summary>A caller with a valid access token.</summary>
    public const string Authenticated = "authenticated";

    /// <summary>A caller whose token names the Moderator or the Admin role.</summary>
    public const string Staff = "staff";

    /// <summary>A caller whose token names the Admin role.</summary>
    public const string Admin = "admin";

    internal const string ModeratorRole = "Moderator";
    internal const string AdminRole = "Admin";

    /// <summary>Every value a route may carry in <c>AuthorizationPolicy</c>.</summary>
    internal static readonly IReadOnlySet<string> Known =
        new HashSet<string>(StringComparer.Ordinal) { Anonymous, Authenticated, Staff, Admin };

    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Authenticated, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser());

        options.AddPolicy(Staff, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireRole(ModeratorRole, AdminRole));

        options.AddPolicy(Admin, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireRole(AdminRole));
    }
}
