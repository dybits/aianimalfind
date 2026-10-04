using System.Diagnostics;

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

        // Binding failures (malformed JSON, wrong content type) must be 400/415 ProblemDetails in every
        // environment, not an exception that only the Development exception page renders.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

        return services;
    }

    internal static void Customize(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.ProblemDetails.Extensions[TraceIdKey] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
    }
}
