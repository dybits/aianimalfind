using Auth.Api.Features.AccountDeletion;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.DevTools;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Jwks;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Auth.Api.Hosting;
using Auth.Infrastructure.Google;
using Microsoft.Extensions.Options;

namespace Auth.Api.Features;

/// <summary>Maps every Auth API endpoint. <c>Program</c> only calls this method.</summary>
internal static class AuthEndpoints
{
    public const string GroupPrefix = "/api/auth";
    public const string Tag = "Auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var auth = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        auth.MapRegister();
        auth.MapLogin();
        auth.MapRefresh();
        auth.MapLogout();
        auth.MapMe();

        // The Google endpoint exists only when Google sign-in is enabled; switched off, the route is not there (404).
        if (IsGoogleEnabled(endpoints))
        {
            auth.MapGoogleSignIn();
        }

        // Role management: Admin only (current roles from the database), its own group and tag.
        endpoints.MapUsers();

        // Deleting my own account (FEAT-010): Authenticated, acts on the caller only, its own group and tag.
        endpoints.MapAccountDeletion();

        // E-mail verification (FEAT-013): opening a link is anonymous (the token is the credential), asking for a new link needs a signed-in caller.
        endpoints.MapEmailVerification();

        endpoints.MapJwks();

        // The manual-test page of the Google sign-in: Development only, and only when Google sign-in is enabled.
        endpoints.MapDevGoogleSignIn();

        return endpoints;
    }

    internal static bool IsGoogleEnabled(IEndpointRouteBuilder endpoints) =>
        endpoints.ServiceProvider.GetService<IOptions<GoogleOptions>>()?.Value.Enabled ?? false;
}
