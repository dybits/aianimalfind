using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Brings the session cookie up to date after the address was verified (FEAT-013, ADR-0025): the claim <c>email_verified</c> lives in the cookie, and an
/// access token cannot be revoked, so the page asks Auth again and, when the address is verified, refreshes the token pair through the one
/// <see cref="ISessionRefreshCoordinator"/> (never a second refresh of the same token) and re-issues the cookie.
/// </summary>
internal interface ISessionVerificationRefresh
{
    /// <summary><see langword="true"/> when the cookie says "not verified" but Auth says the address is verified (one <c>GET /api/auth/me</c> call).</summary>
    Task<bool> NeedsSyncAsync(HttpContext httpContext, CancellationToken cancellationToken);

    /// <summary>
    /// Refreshes the token pair of this browser's session and re-issues the cookie with the current account (verified claim included).
    /// <see langword="false"/> when nothing changed (not signed in, Auth away, session ended - the cookie is then removed).
    /// </summary>
    Task<bool> RefreshAsync(HttpContext httpContext, CancellationToken cancellationToken);
}

/// <inheritdoc cref="ISessionVerificationRefresh"/>
internal sealed class SessionVerificationRefresh(
    IAuthApiClient client,
    ISessionRefreshCoordinator coordinator,
    TimeProvider time,
    ILogger<SessionVerificationRefresh> logger) : ISessionVerificationRefresh
{
    public async Task<bool> NeedsSyncAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (httpContext.User.Identity?.IsAuthenticated != true || IsVerified(httpContext.User))
        {
            return false;
        }

        var accessToken = await httpContext.GetTokenAsync(SessionCookie.Scheme, SessionCookie.AccessTokenName);
        if (string.IsNullOrEmpty(accessToken))
        {
            return false;
        }

        var me = await client.MeAsync(accessToken, cancellationToken);
        return me.IsSuccess && me.Value.EmailVerified;
    }

    public async Task<bool> RefreshAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var authentication = await httpContext.AuthenticateAsync(SessionCookie.Scheme);
        var sessionId = authentication.Principal?.FindFirst(SessionCookie.SessionIdClaim)?.Value;
        var refreshToken = authentication.Properties?.GetTokenValue(SessionCookie.RefreshTokenName);
        if (!authentication.Succeeded || string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(refreshToken) || authentication.Properties is null)
        {
            return false;
        }

        var result = await coordinator.RefreshAsync(sessionId, refreshToken, cancellationToken);
        switch (result)
        {
            case SessionRefreshResult.Refreshed refreshed:
                await ReissueAsync(httpContext, authentication, sessionId, refreshed);
                WebLog.SessionRefreshed(logger, sessionId);
                return true;

            case SessionRefreshResult.Ended ended:
                await httpContext.SignOutAsync(SessionCookie.Scheme);
                WebLog.SessionEnded(logger, sessionId, ended.Cause);
                return false;

            default:
                // Auth is busy or away: the cookie stays as it is and the next page view tries again.
                return false;
        }
    }

    internal static bool IsVerified(ClaimsPrincipal user) =>
        string.Equals(user.FindFirst(SessionCookie.EmailVerifiedClaim)?.Value, "true", StringComparison.Ordinal);

    private async Task ReissueAsync(HttpContext httpContext, AuthenticateResult authentication, string sessionId, SessionRefreshResult.Refreshed refreshed)
    {
        var now = time.GetUtcNow();
        var properties = authentication.Properties!;
        var absoluteEnd = properties.ExpiresUtc ?? now.AddSeconds(refreshed.Tokens.RefreshTokenExpiresInSeconds);

        // The new pair is always stored: the old refresh token is consumed. The 14-day limit is never extended (BR-9).
        properties.StoreTokens(SessionTicketFactory.Tokens(refreshed.Tokens, now));
        var reportedEnd = now.AddSeconds(refreshed.Tokens.RefreshTokenExpiresInSeconds);
        properties.IssuedUtc = now;
        properties.ExpiresUtc = reportedEnd < absoluteEnd ? reportedEnd : absoluteEnd;

        var principal = refreshed.Me is not null
            ? SessionTicketFactory.CreatePrincipal(refreshed.Me, sessionId)
            : authentication.Principal!;

        await httpContext.SignInAsync(SessionCookie.Scheme, principal, properties);
    }
}
