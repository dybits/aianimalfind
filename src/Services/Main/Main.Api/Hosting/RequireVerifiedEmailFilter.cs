using System.Security.Claims;
using Main.Application.Observability;

namespace Main.Api.Hosting;

/// <summary>Marks an endpoint that refuses callers whose e-mail address is not verified (FEAT-013), with the action name used in the log and the metric.</summary>
/// <param name="Action"><c>create</c> or <c>accept</c>.</param>
internal sealed record RequiresVerifiedEmailMetadata(string Action);

/// <summary>
/// Refuses a contact call from an unverified user with <c>403 email-not-verified</c> before the handler runs (FEAT-013, ADR-0025). The decision uses only
/// the <c>email_verified</c> claim of the validated token (missing means not verified) and nothing about the request, so the answer cannot reveal whether
/// a request, a listing or another user exists. A caller without a usable token is left to the endpoint, which answers 401; Moderator and Admin have no bypass.
/// </summary>
internal sealed class RequireVerifiedEmailFilter(string action) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var principal = context.HttpContext.User;
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user) || user.EmailVerified)
        {
            return next(context);
        }

        var services = context.HttpContext.RequestServices;
        services.GetService<MainMetrics>()?.ContactRefusedUnverified(action);
        var logger = (services.GetService<ILoggerFactory>() ?? Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateLogger("Main.Api.Contact");
        MainLog.ContactRefusedEmailNotVerified(logger, user.Id, action);

        return ValueTask.FromResult<object?>(MainProblems.EmailNotVerified());
    }
}
