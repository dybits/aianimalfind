using Microsoft.AspNetCore.Antiforgery;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Runs right after <c>UseAntiforgery</c>. When the antiforgery check of the endpoint failed, the framework would let the page
/// endpoint answer with a plain-text 400 that names the mechanism. This answers first with the generic page and the same 400
/// status, so nothing technical is shown and the page endpoint never runs.
/// </summary>
internal sealed class AntiforgeryFailureMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Features.Get<IAntiforgeryValidationFeature>() is { IsValid: false }
            ? GenericErrorPage.WriteAsync(context, StatusCodes.Status400BadRequest)
            : next(context);
    }
}
