using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Cookie events of the session. <see cref="ValidatePrincipal"/> refreshes the token pair inside the HTTP request when the access
/// token is about to expire (design section 6.2); the challenge and refusal redirects carry a validated return URL (BR-8) and,
/// after a session ended, the fixed reason marker; nothing else from the request is ever put into the URL.
/// </summary>
internal sealed class SessionCookieEvents(
    ISessionRefreshCoordinator coordinator,
    IOptions<SessionOptions> options,
    TimeProvider time,
    ILogger<SessionCookieEvents> logger) : CookieAuthenticationEvents
{
    private const string LoginPath = "/login";
    private const string AccessDeniedPath = "/access-denied";

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Static assets are public and cacheable: they never refresh a session (no 7203 noise while Auth is down, and no renewed
        // cookie on a response that a cache may keep). The next page request does the refresh.
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<StaticAssetDescriptor>() is not null)
        {
            return;
        }

        var now = time.GetUtcNow();
        var properties = context.Properties;
        var sessionId = context.Principal?.FindFirst(SessionCookie.SessionIdClaim)?.Value;
        var accessExpiresAt = ReadExpiry(properties.GetTokenValue(SessionCookie.AccessTokenExpiresAtName));
        var refreshToken = properties.GetTokenValue(SessionCookie.RefreshTokenName);

        // A ticket that lacks what a session needs, or that is past its absolute end, is not a session.
        if (string.IsNullOrEmpty(sessionId)
            || string.IsNullOrEmpty(refreshToken)
            || string.IsNullOrEmpty(properties.GetTokenValue(SessionCookie.AccessTokenName))
            || accessExpiresAt is null
            || properties.ExpiresUtc is not { } absoluteEnd
            || now >= absoluteEnd)
        {
            await RejectAsync(context);
            return;
        }

        if (accessExpiresAt.Value - now > options.Value.RefreshBeforeExpiry)
        {
            return;
        }

        SessionRefreshResult result;
        try
        {
            result = await coordinator.RefreshAsync(sessionId, refreshToken, context.HttpContext.RequestAborted);
        }
        catch (OperationCanceledException) when (context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The browser went away while this request waited: nothing to decide, and no error to log.
            return;
        }

        switch (result)
        {
            case SessionRefreshResult.Refreshed refreshed:
                Renew(context, sessionId, refreshed, now, absoluteEnd);
                WebLog.SessionRefreshed(logger, sessionId);
                break;

            case SessionRefreshResult.Ended ended:
                context.HttpContext.Items[SessionCookie.SessionEndedItemKey] = true;
                await RejectAsync(context);
                WebLog.SessionEnded(logger, sessionId, ended.Cause);
                break;

            case SessionRefreshResult.Deferred deferred:
                // Auth is busy or away: the person stays signed in with the old access token and a later request tries again.
                WebLog.SessionRefreshDeferred(logger, sessionId, deferred.Reason);
                break;

            default:
                throw new InvalidOperationException("The refresh coordinator returned an unknown result.");
        }
    }

    public override async Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.Request;

        // The JSON endpoint of the address search has no page to go to: an anonymous script call gets a 401 with a small JSON body (no
        // redirect). The body and the disabled status-page feature keep UseStatusCodePagesWithReExecute from re-running the POST as the
        // not-found page (which would fail antiforgery and answer a 400 HTML page).
        if (request.Path.Equals(Places.PlaceSearchEndpoint.Route, StringComparison.OrdinalIgnoreCase))
        {
            context.HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>()?.Enabled = false;
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { message = UiText.PlaceSearchSignIn });
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.CacheControl = "no-store";
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.ContentLength = bytes.Length;
            await context.Response.Body.WriteAsync(bytes, context.HttpContext.RequestAborted);
            return;
        }

        var target = ReturnUrlPolicy.Resolve($"{request.PathBase}{request.Path}{request.QueryString}");
        var url = $"{LoginPath}?returnUrl={Uri.EscapeDataString(target)}";
        if (context.HttpContext.Items.ContainsKey(SessionCookie.SessionEndedItemKey))
        {
            url += $"&reason={SessionCookie.SessionEndedReason}";
        }

        context.Response.Redirect(url);
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.Redirect(AccessDeniedPath);
        return Task.CompletedTask;
    }

    private static void Renew(
        CookieValidatePrincipalContext context,
        string sessionId,
        SessionRefreshResult.Refreshed refreshed,
        DateTimeOffset now,
        DateTimeOffset absoluteEnd)
    {
        // Always store the new pair, also when "me" failed: the old refresh token is consumed, so keeping it would make the
        // next refresh a reuse and Auth would revoke the session.
        context.Properties.StoreTokens(SessionTicketFactory.Tokens(refreshed.Tokens, now));

        if (refreshed.Me is not null)
        {
            context.ReplacePrincipal(SessionTicketFactory.CreatePrincipal(refreshed.Me, sessionId));
        }

        // The cookie handler renews with "now + (ExpiresUtc - IssuedUtc)". Issuing the ticket now and keeping the end makes that
        // exactly the old end: a refresh never extends the 14-day limit (BR-9). Auth's seconds are rounded down, so the end can only move earlier.
        var reportedEnd = now.AddSeconds(refreshed.Tokens.RefreshTokenExpiresInSeconds);
        context.Properties.IssuedUtc = now;
        context.Properties.ExpiresUtc = reportedEnd < absoluteEnd ? reportedEnd : absoluteEnd;
        context.ShouldRenew = true;
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(SessionCookie.Scheme);
    }

    private static DateTimeOffset? ReadExpiry(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
}
