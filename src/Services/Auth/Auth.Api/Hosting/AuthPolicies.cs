using Auth.Api.Hosting.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Auth.Api.Hosting;

/// <summary>
/// Authorization policies. <see cref="Authenticated"/> is used by logout and who-am-I. <see cref="Admin"/> guards the role
/// management endpoints; <see cref="Moderator"/> is ready for the moderation features. Both read the caller's <b>current</b>
/// roles from the database (not only the token claim, which can be 15 minutes old) and implement the hierarchy
/// Admin implies Moderator (ADR-0010, D4, US-9).
/// </summary>
internal static class AuthPolicies
{
    /// <summary>A caller with a valid access token.</summary>
    public const string Authenticated = "Authenticated";

    /// <summary>A caller who currently holds Moderator or Admin.</summary>
    public const string Moderator = "Moderator";

    /// <summary>A caller who currently holds Admin.</summary>
    public const string Admin = "Admin";

    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Authenticated, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser());
        options.AddPolicy(Moderator, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(CurrentRoleRequirement.Moderator));
        options.AddPolicy(Admin, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(CurrentRoleRequirement.Admin));
    }
}
