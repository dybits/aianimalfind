using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;

namespace AIAnimalFind.Web.Main;

/// <summary>The access token of the current person's session, or nothing for a visitor.</summary>
internal interface ISessionAccessToken
{
    /// <summary>The token to send to Main as Bearer, or <see langword="null"/> when nobody is signed in.</summary>
    Task<string?> GetAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Reads the access token from the session cookie of the current request. The cookie events have already refreshed an expiring token
/// while the request was authenticated (ADR-0011), so the value read here is the current one. The token is never logged and never
/// leaves the server.
/// </summary>
internal sealed class SessionAccessToken(IHttpContextAccessor accessor) : ISessionAccessToken
{
    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        var context = accessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var token = await context.GetTokenAsync(SessionCookie.Scheme, SessionCookie.AccessTokenName);
        return string.IsNullOrEmpty(token) ? null : token;
    }
}
