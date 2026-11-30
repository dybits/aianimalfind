using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.MatchEmails;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.MyAccount;

/// <summary>The body of <c>PUT /api/my/email-preferences</c>.</summary>
/// <param name="AiMatchEmails">Required: <c>true</c> to get e-mails about very likely AI matches (up to 3 a day), <c>false</c> to stop them. Chip-match e-mails cannot be switched off while a listing is active.</param>
internal sealed record SetEmailPreferencesBody(bool? AiMatchEmails);

/// <summary>
/// The e-mail choices of the signed-in user (FEAT-025, ADR-0037). The user is identified by the access token only: there is no user id in the route or the
/// body, so nobody can read or change another user's choice. Every answer is <c>Cache-Control: no-store</c>.
/// </summary>
internal static class EmailPreferencesEndpoints
{
    public const string GroupPrefix = "/api/my/email-preferences";
    public const string Tag = "My account";
    public const string GetName = "GetMyEmailPreferences";
    public const string SetName = "SetMyEmailPreferences";

    /// <summary>The largest JSON body of the update: one boolean.</summary>
    public const long MaxBodyBytes = 1024;

    internal const string RequiredCode = "aiMatchEmails.required";

    private const string GetDescription =
        "Returns the e-mail choices of the signed-in user: aiMatchEmails (true by default) says whether they get an e-mail about a very likely AI match for one of their " +
        "listings (at most 3 a day, each pair once); chipMatchEmailsAlwaysOn is always true because the e-mail about a listing with the same microchip number is a service " +
        "notice that cannot be switched off while a listing is active. Reading never creates a row; it may refresh the stored verified-address flag from the token (and then lets held match e-mails go). The account of an erased user answers 401 account-deleted.";

    private const string SetDescription =
        "Switches the AI-match e-mails of the signed-in user on or off. The body has one required member, aiMatchEmails (a boolean); a missing member answers 400 " +
        "aiMatchEmails.required and nothing changes. Idempotent: the same value answers 200 with the stored choice. Switching on never sends e-mails about pairs found " +
        "while the choice was off. The choice applies only to the caller: the user id comes from the token and cannot be given. The account of an erased user answers 401 account-deleted.";

    public static IEndpointRouteBuilder MapEmailPreferences(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapGet(string.Empty, GetAsync)
            .WithName(GetName)
            .WithSummary("Get my e-mail preferences")
            .WithDescription(GetDescription)
            .Produces<EmailPreferences>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .WithNoStore();

        group.MapPut(string.Empty, SetAsync)
            .WithName(SetName)
            .WithSummary("Switch AI-match e-mails on or off")
            .WithDescription(SetDescription)
            .WithMetadata(new UploadBodyLimitMetadata(MaxBodyBytes))
            .Produces<EmailPreferences>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> GetAsync(
        ClaimsPrincipal principal,
        [FromServices] GetEmailPreferencesHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CurrentUser.TryGet(principal, requireEmail: false, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var result = await handler.HandleAsync(user.Id, user.EmailVerified, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }

    internal static async Task<IResult> SetAsync(
        [FromBody] SetEmailPreferencesBody body,
        ClaimsPrincipal principal,
        [FromServices] SetEmailPreferencesHandler handler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);

        // The author snapshot needs the token's e-mail like every other write of Main.
        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        if (body.AiMatchEmails is not { } enabled)
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["aiMatchEmails"] = [RequiredCode] });
        }

        var result = await handler.HandleAsync(new SetEmailPreferencesCommand(user.Id, user.Email!, user.EmailVerified, enabled), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : MainProblems.FromFailure(result);
    }
}
