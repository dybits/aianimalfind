using System.Security.Claims;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.AccountDeletion;

/// <summary>
/// The account deletion endpoints under <c>/api/auth/me/deletion</c> (FEAT-010, ADR-0021). Both act on the caller only (the <c>sub</c> of
/// the access token; there is no id anywhere), need a valid access token (<c>Authenticated</c>), are rate limited per caller (the delete call by <c>account-deletion</c>, reading the
/// information by its own, larger <c>account-deletion-info</c> budget) and are sent with <c>Cache-Control: no-store</c>. Documented under the tag <c>Account</c>.
/// </summary>
internal static class AccountDeletionEndpoints
{
    public const string GroupPrefix = AuthEndpoints.GroupPrefix + "/me";
    public const string Route = "/deletion";
    public const string Tag = "Account";
    public const string InfoName = "GetAccountDeletionInfo";
    public const string DeleteName = "DeleteAccount";

    /// <summary>The largest request body of the delete call: a password of 1024 characters fits comfortably.</summary>
    public const long MaxBodyBytes = 4 * 1024;

    private const string Shared =
        "Acts on the caller only: the account is the subject of the access token, there is no id to change. Rate limited per caller " +
        "(RateLimiting:AccountDeletion, 10 requests per 15 minutes by default, for the delete call; reading this information has its own, larger " +
        "budget RateLimiting:AccountDeletionInfo, 60 per 15 minutes; 429 with Retry-After). " +
        "The response is sent with Cache-Control: no-store.";

    private const string InfoDescription =
        "Tells the confirmation page which proof the account needs: 'Password' when the account has a password, 'ConfirmationWord' " +
        "(type DELETE) for a Google-only account. 'blockedReason' is 'LastAdmin' when the caller is the only Admin and cannot delete the " +
        "account; the page then shows no form. Changes nothing and spends no password attempt. A caller whose account is deleted already gets " +
        "410 'account-deleted'. " + Shared;

    private const string DeleteDescription =
        "Permanently deletes the caller's own account after re-authentication. THIS CANNOT BE UNDONE. Send 'password' for an account with a " +
        "password, or 'confirmationWord' = DELETE for a Google-only account; GET this route says which. The password goes through the same " +
        "attempt budget as sign-in (five wrong attempts lock the account for 15 minutes: 429 'reauthentication-locked' with Retry-After). " +
        "A wrong, missing or misplaced proof is 400 'reauthentication-failed' naming the field to fill. The last Admin is refused before the " +
        "proof is used (409 'You are the last Admin. Make another user an Admin first.'), also when two Admins act at the same moment. " +
        "The account, its roles, its Google link and all its sessions are deleted in one transaction; no refresh is possible afterwards. " +
        "An access token that is already issued stays valid for at most 15 minutes, but the Main API refuses every write with it. " +
        "Main then erases the listings, photos and report texts of the account: 'dataErasure' is 'Completed' when Main confirmed during the " +
        "request and 'Pending' when it could not be reached; the erasure is then repeated automatically (at the latest within 30 days). " +
        "Deleted: the account, its listings of every status, their photos and the comments of its reports. Kept: pseudonymous audit entries. " +
        "If the account has a confirmed e-mail address, one confirmation e-mail is sent after Main confirms the erasure; the address is kept " +
        "only for that send (at most 24 hours after the erasure completed). " +
        "A second submit gets 410 'account-deleted'; a role change in progress gets 409 'role-change-in-progress' (nothing changed, try again). " +
        "The request body is limited to 4 KB. " + Shared;

    public static IEndpointRouteBuilder MapAccountDeletion(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Its own group (not part of the Auth group) so that the tag is Account and not Auth + Account.
        var account = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId()
            .RequireAuthorization(AuthPolicies.Authenticated)
            .WithNoStore();

        account.MapGet(Route, (ClaimsPrincipal user, [FromServices] GetDeletionInfoHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(user, cancellationToken))
            .WithName(InfoName)
            .WithSummary("Get what is needed to delete my account")
            .WithDescription(InfoDescription)
            .Produces<DeletionInfoResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireRateLimiting(RateLimitPolicies.AccountDeletionInfo);

        account.MapPost(Route, (ClaimsPrincipal user, DeleteAccountRequest request, [FromServices] DeleteAccountHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(user, request, cancellationToken))
            .WithName(DeleteName)
            .WithSummary("Delete my account permanently")
            .WithDescription(DeleteDescription)
            .Produces<DeleteAccountResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireRateLimiting(RateLimitPolicies.AccountDeletion)
            .WithBodyLimit(MaxBodyBytes)
            .WithBodyValidation<RouteHandlerBuilder, DeleteAccountRequest>();

        return endpoints;
    }
}
