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

    /// <summary>
    /// Auth calling Main's internal erase route (FEAT-010): the <c>Internal</c> scheme (service token, internal audience), <c>sub</c> =
    /// <c>Jwt:InternalCaller</c> and <c>scope users.erase</c>. No user token passes.
    /// </summary>
    public const string InternalErasure = "InternalErasure";

    /// <summary>
    /// Auth asking Main's internal removal-check route (FEAT-040, ADR-0043): the <c>Internal</c> scheme, <c>sub</c> = <c>Jwt:InternalCaller</c> and
    /// <c>scope users.removal-check</c>. This scope cannot erase, and the erase scope cannot ask.
    /// </summary>
    public const string InternalRemovalCheck = "InternalRemovalCheck";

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

        options.AddPolicy(InternalErasure, policy => policy
            .AddAuthenticationSchemes(InternalAuthentication.Scheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new InternalCallerRequirement(InternalAuthentication.ErasureScope)));

        options.AddPolicy(InternalRemovalCheck, policy => policy
            .AddAuthenticationSchemes(InternalAuthentication.Scheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new InternalCallerRequirement(InternalAuthentication.RemovalCheckScope)));
    }
}
