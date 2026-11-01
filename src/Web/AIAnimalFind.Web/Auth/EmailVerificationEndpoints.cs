using System.Globalization;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The BFF endpoints of e-mail verification (FEAT-013, ADR-0025). <c>POST /verify-email/confirm</c> opens a link: anonymous (people open the mail on
/// another device), antiforgery-checked, the token read from the form body only and never logged or put into a redirect. <c>POST
/// /account/email-verification/resend</c> asks for a new link for the signed-in person. <c>GET /account/email-verification/sync</c> renews the
/// session cookie when the address became verified elsewhere. Every answer is a 303 to a page with a fixed result name; Auth's wording never
/// reaches the page. UI-internal, not a public API: not in OpenAPI.
/// </summary>
internal static class EmailVerificationEndpoints
{
    /// <summary>The form field of the confirm POST that carries the token.</summary>
    public const string TokenField = "token";

    public static IEndpointRouteBuilder MapEmailVerification(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // AllowAnonymous on purpose: the single-use token in the form is the credential and the link is opened on any device.
        endpoints.MapPost(VerificationPaths.ConfirmPostPath, (HttpContext context, [FromServices] IAntiforgery antiforgery, [FromServices] IAuthApiClient client,
                [FromServices] ISessionVerificationRefresh refresh) => ConfirmAsync(context, antiforgery, client, refresh))
            .WithName("ConfirmEmailVerification")
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints.MapPost(VerificationPaths.ResendPostPath, (HttpContext context, [FromServices] IAntiforgery antiforgery, [FromServices] IAuthApiClient client,
                [FromServices] ISessionVerificationRefresh refresh, [FromServices] TimeProvider time) => ResendAsync(context, antiforgery, client, refresh, time))
            .WithName("ResendEmailVerification")
            .RequireAuthorization()
            .ExcludeFromDescription();

        endpoints.MapGet(VerificationPaths.SyncPath, (HttpContext context, [FromServices] ISessionVerificationRefresh refresh) => SyncAsync(context, refresh))
            .WithName("SyncEmailVerification")
            .RequireAuthorization()
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static async Task<IResult> ConfirmAsync(HttpContext context, IAntiforgery antiforgery, IAuthApiClient client, ISessionVerificationRefresh refresh)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!await IsAntiforgeryValidAsync(antiforgery, context))
        {
            // A cross-site, stale or scanner request: Auth is never asked and nothing changes.
            return new GenericErrorResult();
        }

        var token = context.Request.HasFormContentType ? (await context.Request.ReadFormAsync(context.RequestAborted))[TokenField].ToString() : string.Empty;
        if (string.IsNullOrWhiteSpace(token))
        {
            return Redirect(VerificationPaths.VerifyPath, VerificationPaths.ResultInvalid);
        }

        var result = await client.ConfirmEmailAsync(token.Trim(), context.RequestAborted);
        if (!result.IsSuccess)
        {
            return Redirect(VerificationPaths.VerifyPath, ResultOf(VerificationFailureMapper.Map(result.Failure, TimeProvider.System).Kind));
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            // This browser is signed in: bring its cookie up to date at once, so the banner is gone on the next page.
            await refresh.RefreshAsync(context, context.RequestAborted);
        }

        return Redirect(VerificationPaths.VerifyPath, result.Value.AlreadyVerified ? VerificationPaths.ResultAlreadyVerified : VerificationPaths.ResultVerified);
    }

    internal static async Task<IResult> ResendAsync(
        HttpContext context, IAntiforgery antiforgery, IAuthApiClient client, ISessionVerificationRefresh refresh, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!await IsAntiforgeryValidAsync(antiforgery, context))
        {
            return new GenericErrorResult();
        }

        var accessToken = await context.GetTokenAsync(SessionCookie.Scheme, SessionCookie.AccessTokenName);
        if (string.IsNullOrEmpty(accessToken))
        {
            return Redirect(VerificationPaths.StatusPath, VerificationPaths.ResultUnavailable);
        }

        var result = await client.ResendVerificationAsync(accessToken, context.RequestAborted);
        if (result.IsSuccess)
        {
            if (result.Value.AlreadyVerified)
            {
                await refresh.RefreshAsync(context, context.RequestAborted);
                return Redirect(VerificationPaths.StatusPath, VerificationPaths.ResultAlreadyVerified);
            }

            return Redirect(VerificationPaths.StatusPath, VerificationPaths.ResultSent);
        }

        var failure = VerificationFailureMapper.Map(result.Failure, time);
        if (failure.Kind == VerificationFailureKind.SessionEnded)
        {
            await context.SignOutAsync(SessionCookie.Scheme);
            return new SeeOtherResult($"/login?returnUrl={Uri.EscapeDataString(VerificationPaths.StatusPath)}&reason={SessionCookie.SessionEndedReason}");
        }

        var query = failure.RetryAt is { } at && (failure.Kind is VerificationFailureKind.Cooldown or VerificationFailureKind.HourlyLimit)
            ? $"&until={at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}"
            : string.Empty;
        return new SeeOtherResult($"{VerificationPaths.StatusPath}?result={ResultOf(failure.Kind)}{query}");
    }

    internal static async Task<IResult> SyncAsync(HttpContext context, ISessionVerificationRefresh refresh)
    {
        ArgumentNullException.ThrowIfNull(context);

        // A GET must not change the session on its own (SEC-013-03): only when the cookie says "not verified" and Auth says "verified" is
        // the token pair rotated and the cookie re-issued. Anything else (a cross-site navigation, a repeated call) just redirects.
        if (await refresh.NeedsSyncAsync(context, context.RequestAborted))
        {
            await refresh.RefreshAsync(context, context.RequestAborted);
        }

        // synced=1: whatever the refresh achieved, the status page does not come back here again (SEC-013-02, no redirect loop).
        return new SeeOtherResult(VerificationPaths.SyncedStatusPath);
    }

    /// <summary>The fixed result name of a failure kind (the page chooses its text from it).</summary>
    internal static string ResultOf(VerificationFailureKind kind) => kind switch
    {
        VerificationFailureKind.LinkExpired => VerificationPaths.ResultExpired,
        VerificationFailureKind.LinkNoLongerValid => VerificationPaths.ResultNoLongerValid,
        VerificationFailureKind.LinkInvalid => VerificationPaths.ResultInvalid,
        VerificationFailureKind.Cooldown => VerificationPaths.ResultCooldown,
        VerificationFailureKind.HourlyLimit => VerificationPaths.ResultHourlyLimit,
        VerificationFailureKind.Throttled => VerificationPaths.ResultThrottled,
        _ => VerificationPaths.ResultUnavailable,
    };

    private static SeeOtherResult Redirect(string path, string result) => new SeeOtherResult($"{path}?result={result}");

    private static async Task<bool> IsAntiforgeryValidAsync(IAntiforgery antiforgery, HttpContext context)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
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
