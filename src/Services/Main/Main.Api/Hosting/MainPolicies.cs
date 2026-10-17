using Main.Api.Hosting.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Main.Api.Hosting;

/// <summary>
/// Authorization policies. <see cref="Authenticated"/> is a caller with a valid access token. Owner rules ("only the author edits")
/// are enforced in the handlers by comparing the token <c>sub</c> with the author, answering 404 otherwise (ADR-0012).
/// <see cref="Moderator"/> is a caller whose token names the Moderator or Admin role <b>and</b> whom Auth confirms as staff now
/// (<see cref="CurrentStaffRoleRequirement"/>).
/// </summary>
internal static class MainPolicies
{
    /// <summary>A caller with a valid access token.</summary>
    public const string Authenticated = "Authenticated";

    /// <summary>A Moderator or Admin, confirmed by Auth for this request (Admin includes Moderator).</summary>
    public const string Moderator = "Moderator";

    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Authenticated, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser());

        options.AddPolicy(Moderator, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new CurrentStaffRoleRequirement()));
    }
}
