using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Answer;
using Main.Application.ContactRequests.Create;
using Main.Application.ContactRequests.Queries;
using Main.Application.ContactRequests.Withdraw;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.ContactRequests;

/// <summary>
/// The body of <c>POST /api/contact-requests</c>.
/// </summary>
/// <param name="ListingId">The listing whose author is asked.</param>
/// <param name="AttachedListingIds">One to three of your own Active listings; the author sees them as cards (no free text exists).</param>
/// <param name="Consent">Must be <c>true</c>: you agree to share your e-mail address if the author accepts.</param>
/// <param name="ConsentVersion">The version of the consent text you saw; 1 today.</param>
internal sealed record CreateContactRequestBody(Guid ListingId, Guid[]? AttachedListingIds, bool Consent, int ConsentVersion);

/// <summary>
/// The contact request API (FEAT-011, <c>02-architecture.md</c> sections 3 and 3.1): ask the author of a listing to exchange e-mail
/// addresses. Every route needs a signed-in user (<c>Authenticated</c>) and answers <c>Cache-Control: no-store</c>; Moderator and Admin have
/// no extra rights (BR-10). A request the caller is not a party of answers the same 404 <c>contact-request-not-found</c> as an unknown id.
/// An e-mail address is never part of any answer.
/// </summary>
internal static class ContactRequestsEndpoints
{
    public const string Tag = "ContactRequests";

    public const string EligibilityName = "GetContactEligibility";
    public const string CreateName = "CreateContactRequest";
    public const string ListName = "ListMyContactRequests";
    public const string SummaryName = "GetMyContactRequestSummary";
    public const string DetailName = "GetMyContactRequest";
    public const string WithdrawName = "WithdrawContactRequest";
    public const string AcceptName = "AcceptContactRequest";
    public const string DeclineName = "DeclineContactRequest";

    public const string EligibilityRoute = "/listings/{id:guid}/contact-eligibility";
    public const string CreateRoute = "/contact-requests";
    public const string ListRoute = "/my/contact-requests";
    public const string SummaryRoute = "/my/contact-requests/summary";
    public const string DetailRoute = "/my/contact-requests/{id:guid}";
    public const string WithdrawRoute = "/my/contact-requests/{id:guid}/withdraw";
    public const string AcceptRoute = "/my/contact-requests/{id:guid}/accept";
    public const string DeclineRoute = "/my/contact-requests/{id:guid}/decline";

    /// <summary>The largest JSON body of these routes: a few identifiers.</summary>
    public const long MaxBodyBytes = 4 * 1024;

    private const string EligibilityDescription =
        "Tells which button the listing page shows for the signed-in user: Available (with the user's own Active listings, from which one to " +
        "three are attached to a request), OwnListing, NotContactable (unknown, not Active, deleted or the author's account is gone), " +
        "NoEligibleListing (the user has no Active listing to attach), RequestOpen (with openRequestSentAt), CoolDown and DailyLimit (with " +
        "availableAgainAt), AlreadyShared and EmailNotVerified (the caller's own e-mail address is not verified, so neither sending nor accepting is possible yet; " +
        "decided right after OwnListing and NotContactable). It never answers 404: a public listing id reveals nothing more than the public page.";

    private const string CreateDescription =
        "Asks the author of an Active listing to exchange e-mail addresses. The request must attach one to three of your own Active " +
        "listings and carry your consent (consent = true and a known consentVersion); there is no free text. The author has 7 days to answer; " +
        "nothing is shared before they accept, and you never learn whether a refusal was a decline or an expiry. One open request per " +
        "listing; after any request that was not accepted (also your own withdrawal) the same listing is open again after 24 hours; after an " +
        "accepted one it is closed for good. At most 10 requests in any 24 hours (429 contact-daily-limit with availableAgainAt and " +
        "Retry-After) and 20 attempts per hour. 400 field codes: consent.required, consentVersion.unknown, attachments.required, " +
        "attachments.too-many, attachments.duplicate. Needs a verified e-mail address (the token claim email_verified): otherwise 403 " +
        "'email-not-verified' ('Verify your e-mail first'), decided before anything else is looked at; nothing changes and nothing is shared.";

    private const string ListDescription =
        "Lists the signed-in user's contact requests, 20 per page: requests that are open in effect (stored Open and not past their deadline) first, then all others, newest first inside each group. An overdue request counts as ended. box=received: requests about the user's listings, with the " +
        "stored status (Open, Accepted, Declined, Expired, Cancelled), the closing time and the number of attached listings. box=sent: " +
        "requests the user made, with the user's own words only: Open, Accepted, Withdrawn or NotAccepted (a decline, an expiry and a cancellation " +
        "look the same) and no closing time. page is 1 to 1000 (default 1). The lists are always the caller's own.";

    private const string SummaryDescription =
        "Returns how many contact requests are open for the signed-in user to answer (receivedOpen). Used for the menu badge; an open request " +
        "past its expiry is not counted.";

    private const string DetailDescription =
        "Returns one contact request to its author (box = received: status, closing time and the requester's attached listings as cards, " +
        "always with an attached list) or to its requester (box = sent: status only, no closing time and no attached list). Anyone else - " +
        "another user, a Moderator, an Admin, or an unknown id - gets the same 404 contact-request-not-found. No e-mail address and no " +
        "user id of the other person is ever part of the answer.";

    private const string WithdrawDescription =
        "The requester takes back an Open request. The author is not told. The 24 hour wait for the same listing starts. Idempotent: a " +
        "request that has ended already answers 200 with changed = false and its current status. Only the requester may withdraw; the author " +
        "and everyone else get the same 404 as for an unknown id.";

    private const string AcceptDescription =
        "The author of the request agrees to exchange e-mail addresses. Both people then receive an e-mail with the other person's address " +
        "(it may arrive later than this answer: emailDelivery says Pending, Sent or Failed for the caller's own e-mail). The author's own " +
        "address is refreshed from the token first. The answer is final and idempotent: a request that was answered or has ended already " +
        "answers 200 with changed = false and its current status and nothing is sent again. An accept that finds the listing no longer " +
        "Active, or none of the attached listings, cancels the request instead and answers changed = false with status Cancelled. A request " +
        "past its 7 days is stored as Expired and answered the same way. Only the author may answer; the requester and everyone else get the " +
        "same 404 as for an unknown id. Needs a verified e-mail address (the token claim email_verified): otherwise 403 'email-not-verified' " +
        "('Verify your e-mail first'), answered before the request is looked up, so it never reveals whether the id exists; the request stays Open.";

    private const string DeclineDescription =
        "The author of the request says no. The requester receives the same \"not accepted\" notice as after an expiry and cannot tell the two " +
        "apart; the same 24 hour wait starts. Final and idempotent like accept: an answered or ended request answers 200 with changed = false " +
        "and its current status. Only the author may answer; the requester and everyone else get the same 404 as for an unknown id.";

    public static IEndpointRouteBuilder MapContactRequests(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api")
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapGet(EligibilityRoute, GetEligibilityAsync)
            .WithName(EligibilityName)
            .WithSummary("Check whether the author of a listing can be contacted")
            .WithDescription(EligibilityDescription)
            .Produces<ContactEligibility>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapPost(CreateRoute, CreateAsync)
            .WithName(CreateName)
            .WithSummary("Ask the author of a listing to share e-mail addresses")
            .WithDescription(CreateDescription)
            .WithMetadata(new UploadBodyLimitMetadata(MaxBodyBytes))
            .Produces<ContactRequestCreated>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Contact)
            .RequireVerifiedEmail("create")
            .SyncEmailVerified()
            .WithNoStore();

        group.MapGet(ListRoute, ListAsync)
            .WithName(ListName)
            .WithSummary("List my contact requests")
            .WithDescription(ListDescription)
            .Produces<ContactRequestPage>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapGet(SummaryRoute, SummaryAsync)
            .WithName(SummaryName)
            .WithSummary("Count my open contact requests to answer")
            .WithDescription(SummaryDescription)
            .Produces<ContactSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapGet(DetailRoute, DetailAsync)
            .WithName(DetailName)
            .WithSummary("Get one of my contact requests")
            .WithDescription(DetailDescription)
            .Produces<ContactRequestDetail>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapPost(WithdrawRoute, WithdrawAsync)
            .WithName(WithdrawName)
            .WithSummary("Withdraw a contact request")
            .WithDescription(WithdrawDescription)
            .WithMetadata(new UploadBodyLimitMetadata(MaxBodyBytes))
            .Produces<ContactAnswer>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        group.MapPost(AcceptRoute, AcceptAsync)
            .WithName(AcceptName)
            .WithSummary("Accept a contact request")
            .WithDescription(AcceptDescription)
            .WithMetadata(new UploadBodyLimitMetadata(MaxBodyBytes))
            .Produces<ContactAnswer>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .RequireVerifiedEmail("accept")
            .SyncEmailVerified()
            .WithNoStore();

        group.MapPost(DeclineRoute, DeclineAsync)
            .WithName(DeclineName)
            .WithSummary("Decline a contact request")
            .WithDescription(DeclineDescription)
            .WithMetadata(new UploadBodyLimitMetadata(MaxBodyBytes))
            .Produces<ContactAnswer>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> GetEligibilityAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] GetContactEligibilityHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, id, user.EmailVerified, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> CreateAsync(
        [FromBody] CreateContactRequestBody body,
        ClaimsPrincipal principal,
        [FromServices] CreateContactRequestHandler handler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);

        // The requester's address snapshot is refreshed from the token (A2), so a token without an e-mail cannot send.
        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(
            new CreateContactRequestCommand(user.Id, user.Email!, body.ListingId, body.AttachedListingIds, body.Consent, body.ConsentVersion),
            cancellationToken);

        return result.IsSuccess
            ? TypedResults.Created($"/api{DetailRoute.Replace("{id:guid}", result.Value.Id.ToString("D"), StringComparison.Ordinal)}", result.Value)
            : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> ListAsync(
        ClaimsPrincipal principal,
        [FromServices] ListMyContactRequestsHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] string? box = null,
        [FromQuery] string? page = null)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        int? pageNumber = null;
        if (page is not null)
        {
            // A page that is not a number is a validation error with a stable code, not the framework's plain 400.
            if (!int.TryParse(page, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return MainProblems.Validation(new Dictionary<string, string[]> { ["page"] = ["page.invalid"] });
            }

            pageNumber = parsed;
        }

        var result = await handler.HandleAsync(new ListMyContactRequestsQuery(user.Id, box, pageNumber), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> SummaryAsync(
        ClaimsPrincipal principal,
        [FromServices] GetContactSummaryHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> DetailAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] GetContactRequestHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> AcceptAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] AcceptContactRequestHandler handler,
        CancellationToken cancellationToken)
    {
        // The author's address snapshot is refreshed from the token (A2), so a token without an e-mail cannot accept.
        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(new AcceptContactRequestCommand(user.Id, user.Email!, id), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> DeclineAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] DeclineContactRequestHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(new DeclineContactRequestCommand(user.Id, id), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> WithdrawAsync(
        Guid id,
        ClaimsPrincipal principal,
        [FromServices] WithdrawContactRequestHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(new WithdrawContactRequestCommand(user.Id, id), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }
}
