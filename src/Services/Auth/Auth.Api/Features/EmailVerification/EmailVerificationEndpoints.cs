using System.Security.Claims;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.EmailVerification;

/// <summary>
/// The e-mail verification endpoints (FEAT-013, ADR-0025): opening a link (anonymous, the token is the credential) and asking for a new link
/// (signed in, acts on the caller only). Both are rate limited, sent with <c>Cache-Control: no-store</c> and capped at a 1 KB body.
/// Documented under the tag <c>EmailVerification</c>.
/// </summary>
internal static class EmailVerificationEndpoints
{
    public const string Tag = "EmailVerification";
    public const string ConfirmRoute = AuthEndpoints.GroupPrefix + "/email-verification/confirm";
    public const string ResendRoute = AuthEndpoints.GroupPrefix + "/me/email-verification";
    public const string ConfirmName = "ConfirmEmailVerification";
    public const string ResendName = "ResendEmailVerification";

    /// <summary>The largest request body of both calls.</summary>
    public const long MaxBodyBytes = 1024;

    private const string ConfirmDescription =
        "Opens an e-mail verification link: send the token of the link in the body (never in a URL). AllowAnonymous on purpose: the 256-bit " +
        "single-use token is the credential, and people open the mail on another device where they are not signed in. A malformed token " +
        "(not 43 characters of A-Z a-z 0-9 - _) is a validation error; a well-formed but unknown or tampered token gets 400 'verification-link-invalid' " +
        "with no hint whether any account exists. 410 'verification-link-expired' when the link is older than its 24 hours, 410 " +
        "'verification-link-no-longer-valid' when it was used or replaced by a newer link; nothing changes in these cases. 200 'Verified' when this " +
        "call confirmed the address, 200 'AlreadyVerified' when it was confirmed before (any old link). Confirming does not change the security stamp " +
        "and signs nobody out. Rate limited per client IP (RateLimiting:EmailVerificationConfirm, 20 per 15 minutes; 429 with Retry-After). " +
        "The body is limited to 1 KB. The response is sent with Cache-Control: no-store.";

    private const string ResendDescription =
        "Sends a new verification link to the caller's own address; older links stop working. The account is the subject of the access token, " +
        "there is no id to change. 202 'Sent' when the mail was accepted; 200 'AlreadyVerified' (no mail) for a verified account, also a Google one. " +
        "429 'verification-resend-cooldown' (60 seconds since the last link) and 429 'verification-resend-hourly-limit' (3 links per hour, the " +
        "registration mail counts) carry Retry-After and 'retryAt' (UTC); nothing is sent. 503 'verification-email-unavailable' (with Retry-After) when " +
        "the shared send budget is used up (the counter is not consumed) or the mail provider failed (the request then counts towards the cooldown and " +
        "the hourly cap, because the provider may have accepted the mail). Also rate limited per caller (RateLimiting:EmailVerificationResend, 10 per 15 " +
        "minutes). The body is limited to 1 KB. The response is sent with Cache-Control: no-store.";

    public static IEndpointRouteBuilder MapEmailVerification(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Its own group (not part of the Auth group) so that the tag is EmailVerification and not Auth + EmailVerification.
        var group = endpoints.MapGroup(string.Empty)
            .WithTags(Tag)
            .WithProblemTraceId()
            .WithNoStore();

        // AllowAnonymous: the token in the body is the credential (see the description); nothing else identifies the caller.
        group.MapPost(ConfirmRoute, (ConfirmEmailVerificationRequest request, [FromServices] ConfirmEmailVerificationHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(request, cancellationToken))
            .WithName(ConfirmName)
            .WithSummary("Confirm my e-mail address with a verification link")
            .WithDescription(ConfirmDescription)
            .Produces<ConfirmEmailVerificationResponse>(StatusCodes.Status200OK)
            // One 400 declaration: the validation problem is a superset of the other 400 answers (its "errors" member is optional).
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.EmailVerificationConfirm)
            .WithBodyLimit(MaxBodyBytes)
            .WithBodyValidation<RouteHandlerBuilder, ConfirmEmailVerificationRequest>();

        group.MapPost(ResendRoute, (ClaimsPrincipal user, [FromServices] ResendEmailVerificationHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(user, cancellationToken))
            .WithName(ResendName)
            .WithSummary("Send me a new verification e-mail")
            .WithDescription(ResendDescription)
            .Produces<ResendEmailVerificationResponse>(StatusCodes.Status200OK)
            .Produces<ResendEmailVerificationResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(AuthPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.EmailVerificationResend)
            .WithBodyLimit(MaxBodyBytes);

        return endpoints;
    }
}
