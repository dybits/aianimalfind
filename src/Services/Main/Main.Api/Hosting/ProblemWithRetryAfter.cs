using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Main.Api.Hosting;

/// <summary>
/// A ProblemDetails response that also tells the client when to come back (<c>Retry-After</c>, seconds). It wraps the problem so
/// that <see cref="ProblemTraceIdFilter"/> still finds it and adds the <c>traceId</c>.
/// </summary>
internal sealed class ProblemWithRetryAfter(ProblemHttpResult problem, TimeSpan retryAfter) : IResult, INestedHttpResult
{
    public IResult Result => problem;

    /// <summary>The wrapped problem (for tests and the trace filter).</summary>
    public ProblemHttpResult Problem => problem;

    /// <summary>The <c>Retry-After</c> value in whole seconds (at least one).</summary>
    public int RetryAfterSeconds => (int)Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds));

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        return problem.ExecuteAsync(httpContext);
    }
}
