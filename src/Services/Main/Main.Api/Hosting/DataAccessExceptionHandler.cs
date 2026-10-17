using System.Data.Common;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Main.Api.Hosting;

/// <summary>
/// Answers a failure to use the database (an outage, a serverless resume that took too long, a command timeout) that reaches the
/// pipeline, for example on the read endpoints, with a <c>503</c> ProblemDetails and a <c>Retry-After</c>, and logs the exception
/// <b>type</b> only: the message of a <see cref="DbException"/> names the server and the command (SEC-F5A-03). Any other exception is
/// left to the default handling (500 and the normal error log).
/// </summary>
internal sealed class DataAccessExceptionHandler(IProblemDetailsService problems, ILogger<DataAccessExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>True for the exceptions of a database that cannot be used, also when one is wrapped in another (found in the inner exceptions).</summary>
    internal static bool IsDataAccessFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException or DbUpdateException or RetryLimitExceededException or TimeoutException)
            {
                return true;
            }
        }

        return false;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (!IsDataAccessFailure(exception))
        {
            return false;
        }

        MainLog.DataAccessFailed(logger, exception.GetType().Name);

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = ((int)MainProblems.UnavailableRetryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Unavailable",
                Type = MainProblems.TypeOf(ResultCodes.DatabaseUnavailable),
            },
        });
    }
}
