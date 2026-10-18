using System.Security.Claims;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Reports;
using Main.Domain;
using Main.Domain.Moderation;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Reports;

/// <summary>The body of <c>POST /api/listings/{id}/reports</c>.</summary>
/// <param name="Reason">OffensiveContent, SpamOrScam, WrongOrFake or Other.</param>
/// <param name="Comment">An optional comment of up to 500 characters.</param>
internal sealed record ReportListingRequest(string? Reason, string? Comment);

/// <summary>The answer of a filed report.</summary>
/// <param name="Reported">Always true.</param>
internal sealed record ReportedResponse(bool Reported);

/// <summary><c>POST /api/listings/{id}/reports</c>: a signed-in user reports an Active listing of someone else (US-6).</summary>
internal static class ReportListingEndpoint
{
    public const string GroupPrefix = "/api/listings";
    public const string Tag = "Reports";
    public const string Route = "/{id:guid}/reports";
    public const string Name = "ReportListing";

    private const string Description =
        "Reports an Active listing of another user for a moderator to review. The reason is OffensiveContent, SpamOrScam, WrongOrFake " +
        "or Other; the comment is optional (up to 500 characters). A user reports a listing once (409 already-reported) and at most " +
        "10 listings per rolling hour (429 report-limit with Retry-After). Reporting your own listing answers 403 own-listing; a " +
        "listing that is not Active answers the same 404 as an unknown one. The reporter is visible to staff only, never to the author.";

    public static IEndpointRouteBuilder MapReports(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapPost(Route, HandleAsync)
            .WithName(Name)
            .WithSummary("Report a listing")
            .WithDescription(Description)
            .Produces<ReportedResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Write)
            .WithNoStore();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        Guid id,
        [FromBody] ReportListingRequest request,
        ClaimsPrincipal principal,
        [FromServices] ReportListingHandler handler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The reporter's email is stored in the author snapshot (staff see who reported), so it is required like on every write.
        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        var reason = ParseReason(request.Reason);
        if (reason is null)
        {
            return MainProblems.Validation(new Dictionary<string, string[]> { ["reason"] = [DomainErrorCodes.ReasonInvalid] });
        }

        var result = await handler.HandleAsync(new ReportListingCommand(user.Id, user.Email!, id, reason.Value, request.Comment), cancellationToken);

        return result.IsSuccess
            ? TypedResults.Json(new ReportedResponse(true), statusCode: StatusCodes.Status201Created)
            : MainProblems.FromFailure(result);
    }

    /// <summary>The names of the enum only (any case): never a number, never a comma list.</summary>
    internal static ReportReason? ParseReason(string? text)
    {
        var trimmed = text?.Trim();
        return !string.IsNullOrEmpty(trimmed) && CreateListingFormReader.TryParseEnum<ReportReason>(trimmed, out var reason) ? reason : null;
    }
}
