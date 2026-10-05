using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace Auth.Api.Hosting;

/// <summary>
/// Makes every error response an RFC 9457 <c>application/problem+json</c> body with a <c>traceId</c>.
/// </summary>
internal static class ProblemDetailsSetup
{
    internal const string TraceIdKey = "traceId";

    public static IServiceCollection AddAuthProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = Customize);

        // Binding failures (malformed JSON, wrong content type, oversized body) are thrown as BadHttpRequestException and
        // answered by BadRequestExceptionHandler with a 400/413/415 ProblemDetails that has a detail, in every environment.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddExceptionHandler<BadRequestExceptionHandler>();

        // A client mistake is not a server error: no error log entry (and no exception text) for it.
        services.Configure<ExceptionHandlerOptions>(options =>
            options.SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException);

        return services;
    }

    internal static void Customize(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.ProblemDetails.Extensions[TraceIdKey] = TraceId(context.HttpContext);

        // Oversized bodies and wrong content types are answered by the framework or Kestrel, not by the handler above.
        context.ProblemDetails.Detail ??= context.ProblemDetails.Status switch
        {
            StatusCodes.Status413PayloadTooLarge => BadRequestExceptionHandler.TooLargeDetail,
            StatusCodes.Status415UnsupportedMediaType => BadRequestExceptionHandler.UnsupportedMediaTypeDetail,
            _ => null,
        };
    }

    /// <summary>The correlation id of the request: the current activity id, else the ASP.NET Core trace identifier.</summary>
    internal static string TraceId(HttpContext httpContext) => Activity.Current?.Id ?? httpContext.TraceIdentifier;
}
