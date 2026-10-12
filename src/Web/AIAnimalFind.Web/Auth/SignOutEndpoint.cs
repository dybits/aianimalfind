using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// <c>POST /account/logout</c>, the BFF sign-out (design section 3.2). Only a signed-in session can end itself and the request needs
/// the antiforgery proof. Auth is asked to revoke the refresh token on a best-effort basis; the local cookie is deleted in every
/// case, so a person is never stuck signed in because Auth is away. UI-internal, not a public API: it is not in OpenAPI.
/// </summary>
internal static class SignOutEndpoint
{
    public const string Route = "/account/logout";

    /// <summary>The query value on the home page that tells the person only this device was signed out.</summary>
    public const string LocalOnlyQuery = "signedOut=local";

    public static IEndpointRouteBuilder MapSignOut(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(Route, HandleAsync)
            .WithName("SignOut")
            .RequireAuthorization() // Only a signed-in session can be ended; an anonymous caller is redirected to /login.
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthApiClient client,
        [FromServices] ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            // A cross-site or stale request: nothing changes, not even the session.
            return new GenericErrorResult();
        }

        var accessToken = await context.GetTokenAsync(SessionCookie.Scheme, SessionCookie.AccessTokenName);
        var refreshToken = await context.GetTokenAsync(SessionCookie.Scheme, SessionCookie.RefreshTokenName);
        var sessionId = context.User.FindFirst(SessionCookie.SessionIdClaim)?.Value ?? string.Empty;

        var serverConfirmed = false;
        if (!string.IsNullOrEmpty(accessToken) && !string.IsNullOrEmpty(refreshToken))
        {
            try
            {
                serverConfirmed = (await client.LogoutAsync(accessToken, refreshToken, context.RequestAborted)).IsSuccess;
            }
            catch (OperationCanceledException)
            {
                // The browser went away; the local session is still ended below.
            }
        }

        await context.SignOutAsync(SessionCookie.Scheme);

        WebLog.SignedOut(loggerFactory.CreateLogger(typeof(SignOutEndpoint).FullName!), sessionId, serverConfirmed);
        return new SeeOtherResult(serverConfirmed ? "/" : "/?" + LocalOnlyQuery);
    }

    /// <summary>The generic page with status 400, for a failed antiforgery check.</summary>
    private sealed class GenericErrorResult : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) => GenericErrorPage.WriteAsync(httpContext, StatusCodes.Status400BadRequest);
    }

    /// <summary>A 303 so that the browser follows with a GET (the post is never repeated by Back or reload).</summary>
    private sealed class SeeOtherResult(string location) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            httpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
            httpContext.Response.Headers.Location = location;
            return Task.CompletedTask;
        }
    }
}
