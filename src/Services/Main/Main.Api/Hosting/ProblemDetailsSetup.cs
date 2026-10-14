using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace Main.Api.Hosting;

/// <summary>
/// Makes every error response an RFC 9457 <c>application/problem+json</c> body with a <c>traceId</c>. Binding failures (an unreadable
/// form, a body that is too large, a wrong content type) are answered by <see cref="BadRequestExceptionHandler"/> and never echo a
/// value the caller sent.
/// </summary>
internal static class ProblemDetailsSetup
{
    internal const string TraceIdKey = "traceId";

    public static IServiceCollection AddMainProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = Customize);

        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddExceptionHandler<BadRequestExceptionHandler>();
        services.AddExceptionHandler<DataAccessExceptionHandler>();

        // A client mistake is not a server error, and a database failure is logged by its handler with the type only: no default error
        // log entry (it would carry the exception text) for either.
        services.Configure<ExceptionHandlerOptions>(options =>
            options.SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException || DataAccessExceptionHandler.IsDataAccessFailure(context.Exception));

        return services;
    }

    internal static void Customize(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.ProblemDetails.Extensions[TraceIdKey] = TraceId(context.HttpContext);

        // Oversized bodies and wrong content types are answered by the framework or Kestrel, not by a handler.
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
