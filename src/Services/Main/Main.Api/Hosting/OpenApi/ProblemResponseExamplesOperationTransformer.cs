using System.Text.Json.Nodes;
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
                break;

            case "403":
                if (operationId == ReportListingEndpoint.Name)
                {
                    yield return (
                        "OwnListing",
                        "The listing belongs to the caller; nobody reports their own listing",
                        Problem(403, "Forbidden", MainProblems.TypeOf("own-listing")));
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
                    if (operationId == MatchesEndpoints.DismissName)
                    {
                        yield return (
                            "MatchNotFound",
                            "The counterpart is not a current suggestion for this listing (also when it does not exist): one answer for both",
                            Problem(404, "Not Found", MainProblems.TypeOf("match-not-found")));
                    }

                    break;
                }

                yield return ("NotFound", "Unknown, deleted or hidden: one answer for all three", Problem(404, "Not Found", Rfc9110 + "15.5.5"));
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
        operationId is ModerationEndpoints.StaffMatchesName or MatchesEndpoints.ChipMatchesName or MatchesEndpoints.MatchesName or MatchesEndpoints.DismissName or MatchesEndpoints.UndoName;

    private static bool IsModeration(string? operationId) =>
        operationId is ModerationEndpoints.QueueName or ModerationEndpoints.StaffListingName or ModerationEndpoints.RemoveName
            or ModerationEndpoints.RestoreName or ModerationEndpoints.DismissName or ModerationEndpoints.StaffMatchesName;

    private static IEnumerable<(string Name, string Summary, JsonObject Value)> ConflictExamples(string? operationId)
    {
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

        if (operationId is MatchesEndpoints.ChipMatchesName or MatchesEndpoints.MatchesName or MatchesEndpoints.DismissName)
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
                    ["phone"] = new JsonArray("phone.invalid"),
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
        GetListingPhotoEndpoint.Name => (
            "InvalidSize",
            "The size is neither thumb nor full",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["size"] = new JsonArray("size.invalid") })),
        _ => (
            "ValidationFailed",
            "A query parameter is out of range",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject { ["pageSize"] = new JsonArray("pageSize.out-of-range") })),
    };

    private static JsonObject Problem(int status, string title, string type, string? detail = null, JsonObject? errors = null)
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

        problem["traceId"] = TraceId;
        return problem;
    }
}
