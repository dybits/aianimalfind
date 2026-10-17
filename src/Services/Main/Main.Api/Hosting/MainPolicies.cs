using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Main.Api.Hosting;

/// <summary>
/// Authorization policies. <see cref="Authenticated"/> is a caller with a valid access token. Owner rules ("only the author edits")
/// are enforced in the handlers by comparing the token <c>sub</c> with the author, answering 404 otherwise (ADR-0012). The
/// <c>Moderator</c> policy arrives with the moderation feature.
/// </summary>
internal static class MainPolicies
{
    /// <summary>A caller with a valid access token.</summary>
    public const string Authenticated = "Authenticated";

    public static void Configure(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Authenticated, policy => policy
            .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser());
    }
}
