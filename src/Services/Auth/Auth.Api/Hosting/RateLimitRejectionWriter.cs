using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>
/// Writes the response of a throttled request: <c>429</c>, a <c>Retry-After</c> header (seconds) and a ProblemDetails
/// body. The wait comes from the limiter's lease; if the lease has none, one segment of the endpoint's policy window is used.
/// </summary>
internal static class RateLimitRejectionWriter
{
    internal const string Detail = "Too many requests. Try again later.";
    internal const string ProblemType = "https://datatracker.ietf.org/doc/html/rfc6585#section-4";

    public static async ValueTask WriteAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.HttpContext;
        var retryAfter = ResolveRetryAfter(context);

        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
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

    private static TimeSpan ResolveRetryAfter(OnRejectedContext context)
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var fromLease) && fromLease > TimeSpan.Zero)
        {
            return fromLease;
        }

        var options = context.HttpContext.RequestServices.GetService<IOptions<RateLimitingOptions>>()?.Value ?? new RateLimitingOptions();
        var policyName = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        // A sliding-window lease carries no RetryAfter. A permit frees up when the oldest segment leaves the window, so
        // one segment is the honest upper bound, not the whole window.
        var rule = RateLimitPolicies.RuleFor(policyName, options);
        return TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond, rule.Window.Ticks / rule.Segments));
    }
}
