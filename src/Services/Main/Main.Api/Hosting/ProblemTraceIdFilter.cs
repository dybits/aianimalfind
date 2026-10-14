using Microsoft.AspNetCore.Http.HttpResults;

namespace Main.Api.Hosting;

/// <summary>
/// Adds the <c>traceId</c> extension to ProblemDetails results that endpoints return themselves (<c>TypedResults.Problem</c>,
/// <c>ValidationProblem</c>); errors written by the framework get it from <see cref="ProblemDetailsSetup.Customize"/>.
/// </summary>
internal sealed class ProblemTraceIdFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var result = await next(context);

        var problem = Unwrap(result) switch
        {
            ProblemHttpResult http => http.ProblemDetails,
            ValidationProblem validation => validation.ProblemDetails,
            _ => null,
        };

        problem?.Extensions[ProblemDetailsSetup.TraceIdKey] = ProblemDetailsSetup.TraceId(context.HttpContext);

        return result;
    }

    private static object? Unwrap(object? result)
    {
        while (result is INestedHttpResult nested)
        {
            result = nested.Result;
        }

        return result;
    }
}
