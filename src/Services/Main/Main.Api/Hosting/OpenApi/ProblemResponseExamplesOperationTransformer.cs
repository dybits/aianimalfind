using System.Text.Json.Nodes;
using Main.Api.Features.ContactRequests;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
using Main.Api.Features.Moderation;
using Main.Api.Features.MyListings;
using Main.Api.Features.Reports;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// Adds named <c>application/problem+json</c> examples to the error responses an operation declares (400, 401, 404, 409, 410, 413,
/// 415, 429, 503). The examples mirror the real payloads: the problem types (RFC 9110 links and
/// <c>https://aianimalfind.dev/problems/&lt;code&gt;</c>), the stable codes in <c>errors</c>, and the <c>traceId</c> extension.
/// No example contains a real value.
/// </summary>
internal sealed class ProblemResponseExamplesOperationTransformer : IOpenApiOperationTransformer
{
    internal const string ProblemMediaType = "application/problem+json";

    private const string TraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-00";
    private const string Rfc9110 = "https://tools.ietf.org/html/rfc9110#section-";

    private static readonly string[] _statusCodes = ["400", "401", "403", "404", "409", "410", "413", "415", "429", "503"];

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.Responses is null)
        {
            return Task.CompletedTask;
        }

        foreach (var statusCode in _statusCodes)
        {
            if (!operation.Responses.TryGetValue(statusCode, out var response)
                || response.Content is null
                || !response.Content.TryGetValue(ProblemMediaType, out var mediaType))
            {
                continue;
            }

            mediaType.Examples ??= new Dictionary<string, IOpenApiExample>();
            foreach (var (name, summary, value) in Examples(statusCode, operation.OperationId))
            {
                mediaType.Examples[name] = new OpenApiExample { Summary = summary, Value = value };
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>The examples of one status code of one operation (more than one when the status has several distinct errors).</summary>
    internal static IEnumerable<(string Name, string Summary, JsonObject Value)> Examples(string statusCode, string? operationId)
    {
        switch (statusCode)
        {
            case "400":
                yield return ValidationExample(operationId);
                break;

            case "401":
                yield return ("Unauthorized", "Missing, invalid or expired access token", Problem(401, "Unauthorized", Rfc9110 + "15.5.2"));
                if (IsContact(operationId) || operationId == MatchesEndpoints.ConfirmName)
                {
                    yield return (
                        "AccountDeleted",
                        "The token belongs to an account that was deleted; every call with it is refused",
                        Problem(401, "Unauthorized", MainProblems.TypeOf("account-deleted")));
                }

                break;

            case "403":
                if (operationId == ReportListingEndpoint.Name)
                {
                    yield return (
                        "OwnListing",
                        "The listing belongs to the caller; nobody reports their own listing",
                        Problem(403, "Forbidden", MainProblems.TypeOf("own-listing")));
                }
                else if (operationId == CreateListingEndpoint.Name)
                {
                    yield return (
                        "EmailNotVerified",
                        "The caller's e-mail address is not verified; nothing was read from the request and nothing was stored",
                        Problem(403, "Verify your e-mail first", MainProblems.TypeOf(MainProblems.EmailNotVerifiedCode), "Verify your e-mail address to publish a listing."));
                }
                else if (operationId is ContactRequestsEndpoints.CreateName or ContactRequestsEndpoints.AcceptName or MatchesEndpoints.ConfirmName)
                {
                    yield return (
                        "EmailNotVerified",
                        "The caller's e-mail address is not verified; nothing changed and nothing was shared",
                        Problem(403, "Verify your e-mail first", MainProblems.TypeOf(MainProblems.EmailNotVerifiedCode), "Verify your e-mail address to contact other users."));
                }
                else
                {
                    yield return (
                        "NotStaff",
                        "The caller is not a Moderator or Admin now (Auth confirms the role on every call), or the token never said so",
                        Problem(403, "Forbidden", Rfc9110 + "15.5.4"));
                }

                break;

            case "404":
                if (IsMatches(operationId))
                {
                    yield return (
                        "ListingNotFound",
                        "Unknown, deleted or someone else's listing: one answer for all three",
                        Problem(404, "Not Found", MainProblems.TypeOf("listing-not-found")));
                    if (operationId is MatchesEndpoints.DismissName or MatchesEndpoints.ConfirmName)
                    {
                        yield return (
                            "MatchNotFound",
                            "The counterpart is not a current suggestion for this listing (also when it does not exist): one answer for both",
                            Problem(404, "Not Found", MainProblems.TypeOf("match-not-found")));
                    }

                    break;
                }

                if (IsContact(operationId))
                {
                    yield return (
                        "ContactRequestNotFound",
                        "Unknown, or the caller is not a party of the request (also a Moderator or an Admin): one answer for all",
                        Problem(404, "Not Found", MainProblems.TypeOf("contact-request-not-found")));
                }
                else if (operationId == ManageListingEndpoints.DeleteName)
                {
                    yield return ("NotFound", "Unknown, someone else's or already deleted: one answer for all three (a repeat delete never reveals that the listing existed)", Problem(404, "Not Found", Rfc9110 + "15.5.5"));
                }
                else
                {
                    yield return ("NotFound", "Unknown, deleted or hidden: one answer for all three", Problem(404, "Not Found", Rfc9110 + "15.5.5"));
                }

                break;

            case "409":
                foreach (var example in ConflictExamples(operationId))
                {
                    yield return example;
                }

                break;

            case "410":
                yield return (
                    "ListingClosed",
                    "The listing was closed by its author; nothing else is said",
                    Problem(410, "Gone", MainProblems.TypeOf(MainProblems.ListingClosedCode)));
                break;

            case "413":
                if (operationId is ContactRequestsEndpoints.CreateName or MatchesEndpoints.ConfirmName)
                {
                    yield return (
                        "PayloadTooLarge",
                        "The body is larger than 4 KB",
                        Problem(413, "Payload Too Large", Rfc9110 + "15.5.14", BadRequestExceptionHandler.TooLargeDetail));
                    break;
                }

                yield return (
                    "PayloadTooLarge",
                    "The body is larger than 30 MB",
                    Problem(413, "Payload Too Large", Rfc9110 + "15.5.14", BadRequestExceptionHandler.TooLargeDetail));
                break;

            case "415":
                yield return (
                    "UnsupportedMediaType",
                    "The content type is not multipart/form-data",
                    Problem(415, "Unsupported Media Type", Rfc9110 + "15.5.16", BadRequestExceptionHandler.UnsupportedMediaTypeDetail));
                break;

            case "429":
                if (operationId == CreateListingEndpoint.Name)
                {
                    yield return (
                        "DailyListingLimit",
                        "5 new listings in the last 24 hours; Retry-After says when the oldest one leaves the window",
                        Problem(429, "Too Many Requests", MainProblems.TypeOf("daily-listing-limit")));
                }

                if (operationId is ContactRequestsEndpoints.CreateName or MatchesEndpoints.ConfirmName)
                {
                    yield return (
                        "ContactDailyLimit",
                        "10 requests in the last 24 hours; availableAgainAt (and Retry-After) says when the oldest one leaves the window",
                        Problem(429, "Too Many Requests", MainProblems.TypeOf("contact-daily-limit"), availableAgainAt: "2026-10-29T14:30:00Z"));
                }

                if (operationId == ReportListingEndpoint.Name)
                {
                    yield return (
                        "ReportLimit",
                        "10 reports in the last hour; Retry-After says when the oldest one leaves the window",
                        Problem(429, "Too Many Requests", MainProblems.TypeOf("report-limit")));
                }

                yield return (
                    "TooManyRequests",
                    "The rate limit of the endpoint was exceeded",
                    Problem(429, "Too Many Requests", RateLimitRejectionWriter.ProblemType, RateLimitRejectionWriter.Detail));
                break;

            case "503":
                if (operationId is CreateListingEndpoint.Name or EditListingEndpoint.Name or GetListingPhotoEndpoint.Name)
                {
                    yield return (
                        "PhotoStoreUnavailable",
                        "Blob storage cannot be reached",
                        Problem(503, "Service Unavailable", MainProblems.TypeOf("photo-store-unavailable")));
                }

                if (operationId is CreateListingEndpoint.Name or EditListingEndpoint.Name)
                {
                    yield return (
                        "ImageProcessingBusy",
                        "Too many images are being processed; nothing was uploaded or saved, try again after the wait",
                        Problem(503, "Service Unavailable", MainProblems.TypeOf("image-processing-busy")));
                }

                if (IsModeration(operationId))
                {
                    yield return (
                        "RoleCheckUnavailable",
                        "Auth could not be asked for the current role; the staff action fails closed, try again after the wait",
                        Problem(503, "Service Unavailable", MainProblems.TypeOf(MainProblems.RoleCheckUnavailableCode)));
                }

                if (operationId is not (GetListingPhotoEndpoint.Name or MyListingsEndpoints.Name or GetListingEndpoint.Name))
                {
                    yield return (
                        "DatabaseUnavailable",
                        "The database cannot be reached or the unit of work failed",
                        Problem(503, "Service Unavailable", MainProblems.TypeOf("database-unavailable")));
                }

                if (operationId is not (GetListingPhotoEndpoint.Name or GetListingEndpoint.Name))
                {
                    yield return (
                        "AuthKeysUnavailable",
                        "Auth's signing keys cannot be fetched; the session stays valid, try again",
                        Problem(503, "Service Unavailable", MainProblems.TypeOf(MainProblems.AuthKeysUnavailableCode)));
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "No problem example is defined for this status code.");
        }
    }

    private static bool IsMatches(string? operationId) =>
        operationId is ModerationEndpoints.StaffMatchesName or MatchesEndpoints.ChipMatchesName or MatchesEndpoints.MatchesName or MatchesEndpoints.DismissName or MatchesEndpoints.UndoName or MatchesEndpoints.ConfirmName;

    private static bool IsModeration(string? operationId) =>
        operationId is ModerationEndpoints.QueueName or ModerationEndpoints.StaffListingName or ModerationEndpoints.RemoveName
            or ModerationEndpoints.RestoreName or ModerationEndpoints.DismissName or ModerationEndpoints.StaffMatchesName;

    private static bool IsContact(string? operationId) =>
        operationId is ContactRequestsEndpoints.EligibilityName or ContactRequestsEndpoints.CreateName or ContactRequestsEndpoints.ListName
            or ContactRequestsEndpoints.SummaryName or ContactRequestsEndpoints.DetailName or ContactRequestsEndpoints.WithdrawName
            or ContactRequestsEndpoints.AcceptName or ContactRequestsEndpoints.DeclineName;

    private static IEnumerable<(string Name, string Summary, JsonObject Value)> ContactConflictExamples(string? operationId)
    {
        if (operationId == ContactRequestsEndpoints.CreateName)
        {
            yield return ("ListingNotContactable", "The listing is unknown, not Active, deleted, or its author's account is gone", Problem(409, "Conflict", MainProblems.TypeOf("listing-not-contactable")));
            yield return ("OwnListing", "The listing is the caller's own", Problem(409, "Conflict", MainProblems.TypeOf("own-listing")));
            yield return (
                "AttachmentNotEligible",
                "An attached listing is not the caller's, not Active, deleted or unknown - one code, it never says which",
                Problem(409, "Conflict", MainProblems.TypeOf("attachment-not-eligible")));
            yield return ("ContactRequestOpen", "A request for this listing is still waiting for an answer", Problem(409, "Conflict", MainProblems.TypeOf("contact-request-open")));
            yield return (
                "ContactCooldown",
                "An earlier request for this listing ended without acceptance less than 24 hours ago (a decline, an expiry and a withdrawal look the same)",
                Problem(409, "Conflict", MainProblems.TypeOf("contact-cooldown"), availableAgainAt: "2026-10-29T14:30:00Z"));
            yield return ("ContactAlreadyShared", "An earlier request for this listing was accepted: the addresses were exchanged already", Problem(409, "Conflict", MainProblems.TypeOf("contact-already-shared")));
            yield return ("TryAgain", "Another request of the same user held the quota lock for more than five seconds", Problem(409, "Conflict", MainProblems.TypeOf("try-again")));
        }

        if (operationId is ContactRequestsEndpoints.WithdrawName or ContactRequestsEndpoints.AcceptName or ContactRequestsEndpoints.DeclineName)
        {
            yield return ("TryAgain", "The request was changed at the same moment; try again", Problem(409, "Conflict", MainProblems.TypeOf("try-again")));
        }
    }

    private static IEnumerable<(string Name, string Summary, JsonObject Value)> ConfirmConflictExamples()
    {
        yield return ("MatchDismissed", "The caller hid this counterpart (\"not the same animal\"); undo the dismissal first", Problem(409, "Conflict", MainProblems.TypeOf("match-dismissed")));
        yield return ("ListingNotContactable", "The counterpart is closed, deleted or removed, or its author's account is gone", Problem(409, "Conflict", MainProblems.TypeOf("listing-not-contactable")));
        yield return (
            "MatchRequestReceived",
            "The other person already marked this pair as a match and their request is open: requestId names it, answer it instead (nothing was stored)",
            Problem(409, "Conflict", MainProblems.TypeOf("match-request-received"), requestId: "cccccccc-0000-0000-0000-000000000001"));
        yield return ("ContactRequestOpen", "The caller has an open contact request about the counterpart's listing and never confirmed this pair", Problem(409, "Conflict", MainProblems.TypeOf("contact-request-open")));
        yield return ("ContactAlreadyShared", "The e-mail addresses of the two authors were exchanged already", Problem(409, "Conflict", MainProblems.TypeOf("contact-already-shared")));
        yield return (
            "ContactCooldown",
            "An earlier request about the counterpart ended without acceptance less than 24 hours ago",
            Problem(409, "Conflict", MainProblems.TypeOf("contact-cooldown"), availableAgainAt: "2026-10-29T14:30:00Z"));
        yield return ("TryAgain", "Another request of the same user held the quota lock for more than five seconds", Problem(409, "Conflict", MainProblems.TypeOf("try-again")));
    }

    private static IEnumerable<(string Name, string Summary, JsonObject Value)> ConflictExamples(string? operationId)
    {
        foreach (var example in ContactConflictExamples(operationId))
        {
            yield return example;
        }

        if (operationId == ReportListingEndpoint.Name)
        {
            yield return ("AlreadyReported", "The caller already reported this listing", Problem(409, "Conflict", MainProblems.TypeOf("already-reported")));
        }

        if (operationId == ModerationEndpoints.RemoveName)
        {
            yield return ("ListingNotRemovable", "The listing is already Removed", Problem(409, "Conflict", MainProblems.TypeOf("listing-not-removable")));
        }

        if (operationId == ModerationEndpoints.RestoreName)
        {
            yield return ("ListingNotRemoved", "The listing is not Removed, so there is nothing to restore", Problem(409, "Conflict", MainProblems.TypeOf("listing-not-removed")));
        }

        if (operationId == ModerationEndpoints.DismissName)
        {
            yield return ("NoOpenReports", "The listing has no unresolved reports", Problem(409, "Conflict", MainProblems.TypeOf("no-open-reports")));
        }

        if (operationId is ModerationEndpoints.RemoveName or ModerationEndpoints.RestoreName)
        {
            yield return (
                "ListingModified",
                "Another moderator changed the listing first; nothing was changed",
                Problem(409, "Conflict", MainProblems.TypeOf("listing-modified")));
        }

        if (operationId == ModerationEndpoints.RestoreName)
        {
            yield return (
                "TryAgain",
                "Another request of the author held the quota lock for more than five seconds",
                Problem(409, "Conflict", MainProblems.TypeOf("try-again")));
        }

        if (operationId is CreateListingEndpoint.Name or ManageListingEndpoints.ReopenName)
        {
            yield return (
                "ActiveListingLimit",
                "The user already has 20 Active listings",
                Problem(409, "Conflict", MainProblems.TypeOf("active-listing-limit")));
            yield return (
                "TryAgain",
                "Another request of the same user held the quota lock for more than five seconds",
                Problem(409, "Conflict", MainProblems.TypeOf("try-again")));
        }

        if (operationId == EditListingEndpoint.Name)
        {
            yield return (
                "ListingNotEditable",
                "The listing is Closed or Removed: only an Active listing can be edited",
                Problem(409, "Conflict", MainProblems.TypeOf("listing-not-editable")));
        }

        if (operationId == MatchesEndpoints.DismissName)
        {
            yield return (
                "MatchConfirmed",
                "The author already confirmed this pair (\"this is my pet\"): it cannot be hidden as \"not the same animal\"",
                Problem(409, "Conflict", MainProblems.TypeOf("match-confirmed")));
            yield return (
                "TryAgain",
                "Another request of the same user held the quota lock for more than five seconds",
                Problem(409, "Conflict", MainProblems.TypeOf("try-again")));
        }

        if (operationId == MatchesEndpoints.ConfirmName)
        {
            foreach (var example in ConfirmConflictExamples())
            {
                yield return example;
            }
        }

        if (operationId is MatchesEndpoints.ChipMatchesName or MatchesEndpoints.MatchesName or MatchesEndpoints.DismissName or MatchesEndpoints.ConfirmName)
        {
            yield return (
                "ListingNotActive",
                "The listing is Closed or Removed: matches exist only for an Active listing",
                Problem(409, "Conflict", MainProblems.TypeOf("listing-not-active")));
        }

        if (operationId == ManageListingEndpoints.CloseName)
        {
            yield return (
                "ListingNotActive",
                "The listing is not Active, so it cannot be closed",
                Problem(409, "Conflict", MainProblems.TypeOf("listing-not-active")));
        }

        if (operationId == ManageListingEndpoints.ReopenName)
        {
            yield return (
                "ListingNotClosed",
                "The listing is Active, or Removed by a moderator: only a Closed listing can be reopened",
                Problem(409, "Conflict", MainProblems.TypeOf("listing-not-closed")));
        }

        if (operationId is EditListingEndpoint.Name or ManageListingEndpoints.CloseName or ManageListingEndpoints.ReopenName or ManageListingEndpoints.DeleteName)
        {
            yield return (
                "ListingModified",
                "The listing was changed since it was read (the version is no longer current); nothing was changed",
                Problem(409, "Conflict", MainProblems.TypeOf("listing-modified")));
        }
    }

    private static (string Name, string Summary, JsonObject Value) ValidationExample(string? operationId) => operationId switch
    {
        EditListingEndpoint.Name => (
            "ValidationFailed",
            "Fields are invalid; the values are stable codes, a photo error is keyed photos[i]",
            Problem(
                400,
                "One or more validation errors occurred.",
                Rfc9110 + "15.5.1",
                detail: null,
                new JsonObject
                {
                    ["occurredOn"] = new JsonArray("occurredOn.in-future"),
                    ["description"] = new JsonArray("description.unsafe-characters"),
                    ["chipNumber"] = new JsonArray("chipNumber.characters"),
                    ["photos[1]"] = new JsonArray("photo.unsupported-type"),
                })),
        ManageListingEndpoints.CloseName => (
            "InvalidReason",
            "The reason is not one of Reunited, FoundElsewhere, NoLongerSearching, Other",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["reason"] = new JsonArray("reason.invalid") })),
        CreateListingEndpoint.Name => (
            "ValidationFailed",
            "Fields are invalid; the values are stable codes, a photo error is keyed photos[i]",
            Problem(
                400,
                "One or more validation errors occurred.",
                Rfc9110 + "15.5.1",
                detail: null,
                new JsonObject
                {
                    ["occurredOn"] = new JsonArray("occurredOn.in-future"),
                    ["areaText"] = new JsonArray("areaText.unsafe-characters"),
                    ["radiusMetres"] = new JsonArray("radius.out-of-range"),
                    ["chipNumber"] = new JsonArray("chipNumber.invalid"),
                    ["photos[1]"] = new JsonArray("photo.unsupported-type"),
                })),
        ContactRequestsEndpoints.CreateName => (
            "ValidationFailed",
            "Fields are invalid; the values are stable codes (consent.required, consentVersion.unknown, attachments.required, attachments.too-many, attachments.duplicate)",
            Problem(
                400,
                "One or more validation errors occurred.",
                Rfc9110 + "15.5.1",
                detail: null,
                new JsonObject
                {
                    ["consent"] = new JsonArray("consent.required"),
                    ["attachments"] = new JsonArray("attachments.too-many"),
                })),
        MatchesEndpoints.ConfirmName => (
            "ValidationFailed",
            "The consent is missing or the agreement text version is not the current one (consent.required, consentVersion.unknown), or an id is empty or the two ids are equal",
            Problem(
                400,
                "One or more validation errors occurred.",
                Rfc9110 + "15.5.1",
                detail: null,
                new JsonObject
                {
                    ["consent"] = new JsonArray("consent.required"),
                    ["consentVersion"] = new JsonArray("consentVersion.unknown"),
                })),
        ContactRequestsEndpoints.ListName => (
            "InvalidList",
            "The box is neither received nor sent, or the page is outside 1 to 1000",
            Problem(
                400,
                "One or more validation errors occurred.",
                Rfc9110 + "15.5.1",
                detail: null,
                new JsonObject { ["box"] = new JsonArray("box.invalid"), ["page"] = new JsonArray("page.invalid") })),
        ReportListingEndpoint.Name => (
            "InvalidReport",
            "The reason is not one of OffensiveContent, SpamOrScam, WrongOrFake, Other, or the comment is longer than 500 characters",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["reason"] = new JsonArray("reason.invalid"), ["comment"] = new JsonArray("comment.too-long") })),
        ModerationEndpoints.RemoveName or ModerationEndpoints.RestoreName or ModerationEndpoints.DismissName => (
            "ReasonRequired",
            "The reason is empty or longer than 500 characters",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["reason"] = new JsonArray("reason.required") })),
        SearchListingsEndpoint.Name => (
            "InvalidSearch",
            "Search parameters are invalid; the values are stable codes and never repeat the input",
            Problem(
                400,
                "One or more validation errors occurred.",
                Rfc9110 + "15.5.1",
                detail: null,
                new JsonObject
                {
                    ["radiusKm"] = new JsonArray("radiusKm.out-of-range"),
                    ["species"] = new JsonArray("species.invalid"),
                    ["pageSize"] = new JsonArray("pageSize.out-of-range"),
                })),
        MatchesEndpoints.MatchesName => (
            "InvalidTier",
            "The tier is not a whole number or is outside 0 to the number of configured tier borders minus one (0 to 3 by default)",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["tier"] = new JsonArray("tier.invalid") })),
        GetListingPhotoEndpoint.Name => (
            "InvalidSize",
            "The size is neither thumb nor full",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["size"] = new JsonArray("size.invalid") })),
        _ => (
            "ValidationFailed",
            "A query parameter is out of range",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["pageSize"] = new JsonArray("pageSize.out-of-range") })),
    };

    private static JsonObject Problem(int status, string title, string type, string? detail = null, JsonObject? errors = null, string? availableAgainAt = null, string? requestId = null)
    {
        var problem = new JsonObject
        {
            ["type"] = type,
            ["title"] = title,
            ["status"] = status,
        };

        if (detail is not null)
        {
            problem["detail"] = detail;
        }

        if (errors is not null)
        {
            problem["errors"] = errors;
        }

        if (availableAgainAt is not null)
        {
            problem[MainProblems.AvailableAgainAtKey] = availableAgainAt;
        }

        if (requestId is not null)
        {
            problem[MainProblems.RequestIdKey] = requestId;
        }

        problem["traceId"] = TraceId;
        return problem;
    }
}
