namespace Auth.Api.Hosting;

/// <summary>
/// Rejects requests that announce a body larger than 8 KB with <c>413</c> and a ProblemDetails body, before anything
/// reads it. Kestrel enforces the same limit for bodies without a <c>Content-Length</c> (see
/// <see cref="AuthApiHostingExtensions.ConfigureKestrel"/>).
/// </summary>
internal sealed class RequestBodyLimitMiddleware(RequestDelegate next, IProblemDetailsService problems)
{
    /// <summary>The largest accepted request body in bytes.</summary>
    public const long MaxBodyBytes = 8 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request.ContentLength > MaxBodyBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await problems.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails =
                {
                    Status = StatusCodes.Status413PayloadTooLarge,
                    Title = "Payload Too Large",
                    Detail = "The request body is larger than the allowed limit.",
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.5.14",
                },
            });
            return;
        }

        await next(context);
    }
}
