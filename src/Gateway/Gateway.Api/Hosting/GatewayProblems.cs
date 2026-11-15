using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Forwarder;

namespace Gateway.Api.Hosting;

/// <summary>
/// The few answers the gateway writes itself (everything else is the answer of a service, passed through unchanged). They are
/// ProblemDetails with the same <c>traceId</c> member and the same type URLs as the services use, and they are never cached.
/// </summary>
internal static class GatewayProblems
{
    internal const string TraceIdKey = "traceId";
    internal const string TypePrefix = "https://aianimalfind.dev/problems/";

    /// <summary>The code of a failure to fetch the signing keys of Auth: protected routes answer 503 instead of 401, like the services.</summary>
    internal const string AuthKeysUnavailableCode = "auth-keys-unavailable";

    /// <summary>The code of a service that could not be reached (502), did not answer in time (504) or is not called for now (503).</summary>
    internal const string UpstreamUnavailableCode = "upstream-unavailable";

    internal const string TooManyRequestsType = "https://datatracker.ietf.org/doc/html/rfc6585#section-4";
    internal const string TooManyRequestsDetail = "Too many requests. Try again later.";
    internal const string NoStore = "no-store";

    /// <summary>How long a client should wait before retrying after an outage of Auth.</summary>
    internal static readonly TimeSpan UnavailableRetryAfter = TimeSpan.FromSeconds(30);

    public static IServiceCollection AddGatewayProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions[TraceIdKey] = TraceId(context.HttpContext));

        return services;
    }

    /// <summary>The W3C trace id of the request (the same value the services log and return), or the connection-level identifier.</summary>
    internal static string TraceId(HttpContext httpContext) => Activity.Current?.Id ?? httpContext.TraceIdentifier;

    /// <summary>Answers <c>503 auth-keys-unavailable</c> with <c>Retry-After: 30</c>.</summary>
    public static Task WriteKeysUnavailableAsync(HttpContext httpContext) => WriteAsync(
        httpContext,
        StatusCodes.Status503ServiceUnavailable,
        "Service Unavailable",
        TypePrefix + AuthKeysUnavailableCode,
        detail: null,
        UnavailableRetryAfter);

    /// <summary>Answers <c>429</c> with a <c>Retry-After</c> header (whole seconds, rounded up).</summary>
    public static Task WriteTooManyRequestsAsync(HttpContext httpContext, TimeSpan retryAfter) => WriteAsync(
        httpContext,
        StatusCodes.Status429TooManyRequests,
        "Too Many Requests",
        TooManyRequestsType,
        TooManyRequestsDetail,
        retryAfter);

    /// <summary>
    /// Runs inside the proxy pipeline, after the forwarder. When the service could not be reached, or did not answer in time, and
    /// nothing was sent yet, the answer gets a ProblemDetails body with the trace id: 502 (no connection), 504 (no answer in time) or
    /// 503 with <c>Retry-After</c> (the circuit of the service is open, the service was not called). The cause is in the log of the
    /// proxy only: no address and no exception text reaches the caller.
    /// </summary>
    public static async Task WriteProxyErrorAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (httpContext.Features.Get<IForwarderErrorFeature>() is not { } error || httpContext.Response.HasStarted)
        {
            return;
        }

        if (GatewayResilience.FindBrokenCircuit(error.Exception) is { } broken)
        {
            var wait = broken.RetryAfter
                ?? httpContext.RequestServices.GetRequiredService<IOptions<GatewayResilienceOptions>>().Value.BreakDuration;
            await WriteAsync(
                httpContext,
                StatusCodes.Status503ServiceUnavailable,
                "Service Unavailable",
                TypePrefix + UpstreamUnavailableCode,
                detail: null,
                wait);
            return;
        }

        var status = httpContext.Response.StatusCode == StatusCodes.Status504GatewayTimeout || GatewayResilience.IsAttemptTimeout(error.Exception)
            ? StatusCodes.Status504GatewayTimeout
            : StatusCodes.Status502BadGateway;

        await WriteAsync(
            httpContext,
            status,
            status == StatusCodes.Status504GatewayTimeout ? "Gateway Timeout" : "Bad Gateway",
            TypePrefix + UpstreamUnavailableCode,
            detail: null,
            retryAfter: null);
    }

    private static async Task WriteAsync(HttpContext httpContext, int status, string title, string type, string? detail, TimeSpan? retryAfter)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        httpContext.Response.StatusCode = status;
        httpContext.Response.Headers.CacheControl = NoStore;
        if (retryAfter is { } wait)
        {
            httpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var problems = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = status, Title = title, Type = type, Detail = detail },
        });
    }
}
