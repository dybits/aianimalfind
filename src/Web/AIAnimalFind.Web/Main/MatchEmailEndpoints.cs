using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// <c>POST /account/match-emails</c>, the BFF endpoint of the "Match e-mails" switch on the account page (FEAT-025). A signed-in person only; the antiforgery
/// proof is required; the checkbox member is <c>aiMatchEmails=true</c> when ticked and simply absent when not (absent means off). Web forwards only the
/// person's token; Main acts on the token's <c>sub</c>. The answer is always a 303 back to <c>/account</c> with a notice <i>name</i> from a fixed list
/// (post-redirect-get). UI-internal, not a public API: not in OpenAPI.
/// </summary>
internal static class MatchEmailEndpoints
{
    public static IEndpointRouteBuilder MapMatchEmails(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(MatchEmailTexts.SavePath, (HttpContext context, [FromServices] IAntiforgery antiforgery, [FromServices] IMainApiClient main) =>
                HandleAsync(context, antiforgery, main))
            .WithName("SetMatchEmails")
            .RequireAuthorization()
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(HttpContext context, IAntiforgery antiforgery, IMainApiClient main)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            // A cross-site or stale request: nothing is asked of Main.
            return new GenericErrorResult();
        }

        var enabled = false;
        if (context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            enabled = string.Equals(form["aiMatchEmails"].ToString(), "true", StringComparison.Ordinal);
        }

        var result = await main.SetEmailPreferencesAsync(enabled, context.RequestAborted);
        if (result.IsSuccess)
        {
            return new SeeOtherResult($"/account?saved={MatchEmailTexts.SavedName}");
        }

        if (result.Failure.IsSessionEnded)
        {
            await context.SignOutAsync(SessionCookie.Scheme);
            return new SeeOtherResult($"{MainResultNavigation.LoginPath}?returnUrl={Uri.EscapeDataString(ReturnUrlPolicy.Resolve("/account"))}&reason={SessionCookie.SessionEndedReason}");
        }

        if (result.Failure.IsForbidden)
        {
            return new SeeOtherResult(MainResultNavigation.AccessDeniedPath);
        }

        return new SeeOtherResult($"/account?saved={MatchEmailTexts.FailedName}");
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
