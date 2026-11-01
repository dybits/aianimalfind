using System.Text.Json.Nodes;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Adds a named <c>application/problem+json</c> example to the error responses an operation declares (400, 401, 409,
/// 413, 415, 429, 500). The examples mirror the real payloads: RFC 9110 type links, the exact detail texts of the API, the
/// <c>errors</c> object of validation problems and the <c>traceId</c> extension.
/// </summary>
internal sealed class ProblemResponseExamplesOperationTransformer : IOpenApiOperationTransformer
{
    internal const string ProblemMediaType = "application/problem+json";

    private const string TraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-00";
    private const string Rfc9110 = "https://tools.ietf.org/html/rfc9110#section-";

    private static readonly string[] _statusCodes = ["400", "401", "403", "404", "409", "410", "413", "415", "429", "500", "503"];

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

            var (name, summary, value) = Example(statusCode, operation.OperationId);
            mediaType.Examples ??= new Dictionary<string, IOpenApiExample>();
            mediaType.Examples[name] = new OpenApiExample { Summary = summary, Value = value };

            foreach (var (extraName, extraSummary, extraValue) in AdditionalExamples(statusCode, operation.OperationId))
            {
                mediaType.Examples[extraName] = new OpenApiExample { Summary = extraSummary, Value = extraValue };
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>The further named examples of an operation whose status code has more than one distinct error (Google sign-in).</summary>
    internal static IEnumerable<(string Name, string Summary, JsonObject Value)> AdditionalExamples(string statusCode, string? operationId)
    {
        if (operationId is GrantRoleEndpoint.Name && statusCode == "409")
        {
            yield return (
                "RoleChangeInProgress",
                "Another role change holds the role lock",
                Problem(409, "Conflict", Problems.RoleChangeInProgressType, Problems.RoleChangeInProgressDetail));
            yield break;
        }

        if (operationId is RevokeRoleEndpoint.Name && statusCode == "409")
        {
            yield return (
                "RoleChangeInProgress",
                "Another role change holds the role lock",
                Problem(409, "Conflict", Problems.RoleChangeInProgressType, Problems.RoleChangeInProgressDetail));
            yield break;
        }

        if (operationId is AccountDeletionEndpoints.DeleteName)
        {
            switch (statusCode)
            {
                case "400":
                    yield return (
                        "ConfirmationWordRequired",
                        "A Google-only account must type DELETE",
                        Problem(400, "One or more validation errors occurred.", Problems.ReauthenticationFailedType, detail: null, new JsonObject
                        {
                            ["confirmationWord"] = new JsonArray(Problems.ConfirmationWordMessage),
                        }));
                    yield return (
                        "ValidationFailed",
                        "A field is too long",
                        Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject
                        {
                            ["confirmationWord"] = new JsonArray("ConfirmationWord must be at most 32 characters."),
                        }));
                    yield return (
                        "BadRequest",
                        "The request body is not valid JSON",
                        Problem(400, "Bad Request", Rfc9110 + "15.5.1", BadRequestExceptionHandler.NotJsonDetail));
                    break;

                case "409":
                    yield return (
                        "RoleChangeInProgress",
                        "Another role change or deletion holds the role lock; nothing changed, try again",
                        Problem(409, "Conflict", Problems.RoleChangeInProgressType, Problems.RoleChangeInProgressDetail));
                    break;

                case "429":
                    yield return (
                        "ReauthenticationLocked",
                        "The password attempt budget is spent; the account is locked for a while",
                        Problem(429, "Too Many Requests", Problems.ReauthenticationLockedType, Problems.ReauthenticationLockedDetail));
                    break;
            }

            yield break;
        }

        if (operationId is EmailVerificationEndpoints.ConfirmName)
        {
            switch (statusCode)
            {
                case "400":
                    yield return (
                        "ValidationFailed",
                        "The token is not 43 characters of A-Z a-z 0-9 - _",
                        Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject
                        {
                            ["token"] = new JsonArray("Token must be exactly 43 characters from A-Z, a-z, 0-9, '-' and '_'."),
                        }));
                    break;

                case "410":
                    yield return (
                        "VerificationLinkNoLongerValid",
                        "The link was used or replaced by a newer one",
                        Problem(410, "Gone", Problems.VerificationLinkNoLongerValidType, Problems.VerificationLinkNoLongerValidDetail));
                    break;
            }

            yield break;
        }

        if (operationId is EmailVerificationEndpoints.ResendName && statusCode == "429")
        {
            yield return (
                "VerificationResendHourlyLimit",
                "Three links were issued in the last hour (the registration mail counts)",
                Problem(429, "Too Many Requests", Problems.VerificationResendHourlyLimitType, Problems.VerificationResendHourlyLimitDetail, retryAt: "2026-11-01T12:40:00+00:00"));
            yield break;
        }

        if (operationId != GoogleSignInEndpoint.Name)
        {
            yield break;
        }

        switch (statusCode)
        {
            case "401":
                yield return (
                    "GoogleEmailNotVerified",
                    "Google did not verify the email address",
                    Problem(401, "Unauthorized", Rfc9110 + "15.5.2", Problems.GoogleEmailNotVerifiedDetail));
                break;

            case "409":
                yield return (
                    "GoogleSubjectConflict",
                    "The email belongs to an account with another Google identity",
                    Problem(409, "Conflict", Problems.GoogleSubjectConflictType, Problems.GoogleSubjectConflictDetail));
                yield return (
                    "GoogleSignInConflict",
                    "A concurrent request won the race; try again with a new Google token",
                    Problem(409, "Conflict", Problems.GoogleRaceConflictType, Problems.GoogleRaceConflictDetail));
                break;
        }
    }

    internal static (string Name, string Summary, JsonObject Value) Example(string statusCode, string? operationId) => statusCode switch
    {
        "400" when operationId is GoogleSignInEndpoint.Name => (
            "ValidationFailed",
            "A field is invalid",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject
            {
                ["nonceVerifier"] = new JsonArray("NonceVerifier must be exactly 43 base64url characters (32 random bytes)."),
            })),
        "401" when operationId is GoogleSignInEndpoint.Name => (
            "GoogleSignInFailed",
            "The Google proof is not acceptable (forged, expired, replayed, wrong audience, ...)",
            Problem(401, "Unauthorized", Rfc9110 + "15.5.2", Problems.GoogleSignInFailedDetail)),
        "409" when operationId is GoogleSignInEndpoint.Name => (
            "GoogleLinkNotAllowed",
            "The email matches a password account that Google may not vouch for",
            Problem(409, "Conflict", Problems.GoogleLinkNotAllowedType, Problems.GoogleLinkNotAllowedDetail)),
        "400" when operationId is GrantRoleEndpoint.Name or RevokeRoleEndpoint.Name => (
            "InvalidRole",
            "The role is not Moderator or Admin",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject
            {
                ["role"] = new JsonArray(Problems.InvalidRoleMessage),
            })),
        "400" when operationId is ListUsersEndpoint.Name => (
            "ValidationFailed",
            "A query parameter is invalid",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject
            {
                ["email"] = new JsonArray("Email must be at least 3 characters."),
                ["pageSize"] = new JsonArray("PageSize must be between 1 and 50."),
            })),
        "400" when operationId is AccountDeletionEndpoints.DeleteName => (
            "ReauthenticationFailed",
            "The password is wrong, missing or sent for the other method",
            Problem(400, "One or more validation errors occurred.", Problems.ReauthenticationFailedType, detail: null, new JsonObject
            {
                ["password"] = new JsonArray(Problems.PasswordIncorrectMessage),
            })),
        "409" when operationId is AccountDeletionEndpoints.DeleteName => (
            "LastAdmin",
            "The caller is the last Admin",
            Problem(409, "Conflict", Problems.LastAdminType, Problems.AccountLastAdminDetail)),
        "400" when operationId is EmailVerificationEndpoints.ConfirmName => (
            "VerificationLinkInvalid",
            "A well-formed token that is unknown or was tampered with (the same answer for both)",
            Problem(400, "Bad Request", Problems.VerificationLinkInvalidType, Problems.VerificationLinkInvalidDetail)),
        "410" when operationId is EmailVerificationEndpoints.ConfirmName => (
            "VerificationLinkExpired",
            "The link is older than 24 hours",
            Problem(410, "Gone", Problems.VerificationLinkExpiredType, Problems.VerificationLinkExpiredDetail)),
        "413" when operationId is EmailVerificationEndpoints.ConfirmName or EmailVerificationEndpoints.ResendName => (
            "PayloadTooLarge",
            "The body is larger than 1 KB",
            Problem(413, "Payload Too Large", Rfc9110 + "15.5.14", BadRequestExceptionHandler.TooLargeDetail)),
        "429" when operationId is EmailVerificationEndpoints.ResendName => (
            "VerificationResendCooldown",
            "The last link was issued less than 60 seconds ago",
            Problem(429, "Too Many Requests", Problems.VerificationResendCooldownType, Problems.VerificationResendCooldownDetail, retryAt: "2026-11-01T12:01:00+00:00")),
        "503" when operationId is EmailVerificationEndpoints.ResendName => (
            "VerificationEmailUnavailable",
            "The shared send budget is used up or the mail provider failed",
            Problem(503, "Service Unavailable", Problems.VerificationEmailUnavailableType, Problems.VerificationEmailUnavailableDetail)),
        "503" when operationId is EmailVerificationEndpoints.ConfirmName => (
            "DatabaseUnavailable",
            "The database could not be used (for example it is resuming)",
            Problem(503, "Service Unavailable", Problems.DatabaseUnavailableType, Problems.DatabaseUnavailableDetail)),
        "410" => (
            "AccountDeleted",
            "The account was deleted already",
            Problem(410, "Gone", Problems.AccountDeletedType, Problems.AccountDeletedDetail)),
        "413" when operationId is AccountDeletionEndpoints.DeleteName => (
            "PayloadTooLarge",
            "The body is larger than 4 KB",
            Problem(413, "Payload Too Large", Rfc9110 + "15.5.14", BadRequestExceptionHandler.TooLargeDetail)),
        "503" when operationId is AccountDeletionEndpoints.InfoName or AccountDeletionEndpoints.DeleteName => (
            "DatabaseUnavailable",
            "The database could not be used (for example it is resuming)",
            Problem(503, "Service Unavailable", Problems.DatabaseUnavailableType, Problems.DatabaseUnavailableDetail)),
        "403" => (
            "Forbidden",
            "The caller does not hold the Admin role now",
            Problem(403, "Forbidden", Problems.ForbiddenType)),
        "404" => (
            "UserNotFound",
            "No account has this id",
            Problem(404, "Not Found", Problems.NotFoundType, Problems.UserNotFoundDetail)),
        "409" when operationId is GrantRoleEndpoint.Name => (
            "RoleNotEligible",
            "The user has no Google login from an authoritative email",
            Problem(409, "Conflict", Problems.RoleNotEligibleType, Problems.RoleNotEligibleDetail)),
        "409" when operationId is RevokeRoleEndpoint.Name => (
            "LastAdmin",
            "The revoke would remove the last Admin",
            Problem(409, "Conflict", Problems.LastAdminType, Problems.LastAdminDetail)),
        "503" => (
            "GoogleUnavailable",
            "Google's signing keys cannot be reached",
            Problem(503, "Service Unavailable", Problems.ServiceUnavailableType, Problems.GoogleUnavailableDetail)),
        "400" when operationId is RegisterEndpoint.Name or LoginEndpoint.Name => (
            "ValidationFailed",
            "A field is invalid",
            Problem(400, "One or more validation errors occurred.", Rfc9110 + "15.5.1", detail: null, new JsonObject
            {
                ["email"] = new JsonArray("Email must be a valid email address."),
            })),
        "400" => (
            "BadRequest",
            "The request body is not valid JSON",
            Problem(400, "Bad Request", Rfc9110 + "15.5.1", BadRequestExceptionHandler.NotJsonDetail)),
        "401" => (
            "Unauthorized",
            "Unauthorized",
            Problem(401, "Unauthorized", Rfc9110 + "15.5.2", operationId switch
            {
                LoginEndpoint.Name => Problems.InvalidCredentialsDetail,
                RefreshEndpoint.Name => Problems.InvalidRefreshTokenDetail,
                _ => null,
            })),
        "409" => (
            "EmailTaken",
            "The email is already registered",
            Problem(409, "Conflict", Problems.EmailTakenType, Problems.EmailTakenDetail)),
        "413" => (
            "PayloadTooLarge",
            "The body is larger than 8 KB",
            Problem(413, "Payload Too Large", Rfc9110 + "15.5.14", BadRequestExceptionHandler.TooLargeDetail)),
        "415" => (
            "UnsupportedMediaType",
            "The content type is not application/json",
            Problem(415, "Unsupported Media Type", Rfc9110 + "15.5.16", BadRequestExceptionHandler.UnsupportedMediaTypeDetail)),
        "429" => (
            "TooManyRequests",
            "The rate limit was exceeded",
            Problem(429, "Too Many Requests", RateLimitRejectionWriter.ProblemType, RateLimitRejectionWriter.Detail)),
        "500" => (
            "InternalServerError",
            "An unexpected error occurred",
            Problem(500, "An error occurred while processing your request.", Rfc9110 + "15.6.1")),
        _ => throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "No problem example is defined for this status code."),
    };

    private static JsonObject Problem(int status, string title, string type, string? detail = null, JsonObject? errors = null, string? retryAt = null)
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

        if (retryAt is not null)
        {
            problem["retryAt"] = retryAt;
        }

        problem["traceId"] = TraceId;
        return problem;
    }
}
