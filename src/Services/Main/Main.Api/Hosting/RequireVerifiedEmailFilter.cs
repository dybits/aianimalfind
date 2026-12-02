using System.Security.Claims;
using Main.Application.Observability;

namespace Main.Api.Hosting;

/// <summary>Marks an endpoint that refuses callers whose e-mail address is not verified (FEAT-013), with the action name used in the log and the metric.</summary>
/// <param name="Action"><c>create</c> or <c>accept</c> (contact requests), or <see cref="RequireVerifiedEmailFilter.ListingCreateAction"/> (publishing a listing).</param>
internal sealed record RequiresVerifiedEmailMetadata(string Action);

/// <summary>
/// Refuses a contact call or the publishing of a listing from an unverified user with <c>403 email-not-verified</c> before the handler runs (FEAT-013, ADR-0025,
/// FEAT-028 US-6). The decision uses only
/// the <c>email_verified</c> claim of the validated token (missing means not verified) and nothing about the request, so the answer cannot reveal whether
/// a request, a listing or another user exists. A caller without a usable token is left to the endpoint, which answers 401; Moderator and Admin have no bypass.
/// </summary>
internal sealed class RequireVerifiedEmailFilter(string action) : IEndpointFilter
{
    /// <summary>The action name of <c>POST /api/listings</c> (FEAT-028): it has its own log event (8838) and metric (<c>main.listings.refused_unverified</c>).</summary>
    public const string ListingCreateAction = "listing-create";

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
        var loggerFactory = services.GetService<ILoggerFactory>() ?? Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
        if (action == ListingCreateAction)
        {
            services.GetService<MainMetrics>()?.ListingCreateRefusedUnverified();
            var listingLogger = loggerFactory.CreateLogger("Main.Api.Listings");
            MainLog.ListingCreateRefusedEmailNotVerified(listingLogger, user.Id);
            return ValueTask.FromResult<object?>(MainProblems.EmailNotVerifiedForPublishing());
        }
        else
        {
            services.GetService<MainMetrics>()?.ContactRefusedUnverified(action);
            var contactLogger = loggerFactory.CreateLogger("Main.Api.Contact");
            MainLog.ContactRefusedEmailNotVerified(contactLogger, user.Id, action);
        }

        return ValueTask.FromResult<object?>(MainProblems.EmailNotVerified());
    }
}
