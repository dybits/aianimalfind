using System.Globalization;
using System.Threading.RateLimiting;
using Main.Application.Observability;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Main.Api.Hosting;

/// <summary>
/// Writes the response of a throttled request: <c>429</c>, a <c>Retry-After</c> header (seconds) and a ProblemDetails body. The wait
/// comes from the limiter's lease; if the lease has none, one segment of the endpoint's policy window is used. Counts the rejection
/// in the <c>main.ratelimit.rejected</c> metric and logs the policy name only.
/// </summary>
internal static class RateLimitRejectionWriter
{
    internal const string Detail = "Too many requests. Try again later.";
    internal const string ProblemType = "https://datatracker.ietf.org/doc/html/rfc6585#section-4";

    public static async ValueTask WriteAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.HttpContext;
        var policy = httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "unknown";
        var retryAfter = ResolveRetryAfter(context, policy);

        httpContext.RequestServices.GetService<MainMetrics>()?.RateLimitRejected(policy);
        var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Main.Api.RateLimiting");
        MainLog.RateLimited(logger, policy);

        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        MarkNoStore(httpContext);
        httpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        var problems = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too Many Requests",
                Detail = Detail,
                Type = ProblemType,
            },
        });
    }

    /// <summary>An endpoint that answers <c>no-store</c> does so for the answer the limiter writes in its place too (FEAT-011).</summary>
    private static void MarkNoStore(HttpContext httpContext)
    {
        if (httpContext.GetEndpoint()?.Metadata.GetMetadata<NoStoreMetadata>() is not null)
        {
            NoStoreFilter.Apply(httpContext.Response.Headers);
        }
    }

    private static TimeSpan ResolveRetryAfter(OnRejectedContext context, string policy)
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var fromLease) && fromLease > TimeSpan.Zero)
        {
            return fromLease;
        }

        var options = context.HttpContext.RequestServices.GetService<IOptions<RateLimitingOptions>>()?.Value ?? new RateLimitingOptions();
        // A sliding-window lease carries no RetryAfter. A permit frees up when the oldest segment leaves the window, so one segment is
        // the honest upper bound, not the whole window.
        var rule = RateLimitPolicies.RuleFor(policy, options);
        return TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond, rule.Window.Ticks / rule.Segments));
    }
}
