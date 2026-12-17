using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Jwks;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Adds a named request example (for operations with a body) and a named success-response example to every Auth
/// operation, so Scalar can fill the "Try it" form and show a realistic response. The examples contain no real
/// credentials: tokens and key material are placeholders.
/// </summary>
internal sealed class SuccessExamplesOperationTransformer : IOpenApiOperationTransformer
{
    internal const string JsonMediaType = "application/json";
    internal const string ExampleName = "Example";

    private const string UserId = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private const string AccessTokenPlaceholder = "<JWT access token, valid for 15 minutes>";
    private const string RefreshTokenPlaceholder = "<refresh token, single use>";

    private static readonly FrozenDictionary<string, OperationExample> _examples = new Dictionary<string, OperationExample>
    {
        [RegisterEndpoint.Name] = new(
            "201",
            Request: new JsonObject { ["email"] = "anna.k@example.com", ["password"] = "Sunny-Meadow-42" },
            Response: new JsonObject
            {
                ["id"] = UserId,
                ["email"] = "anna.k@example.com",
                ["roles"] = new JsonArray("User"),
                ["createdAt"] = "2026-10-04T12:00:00+00:00",
                ["verificationEmail"] = "Sent",
            }),
        [LoginEndpoint.Name] = new(
            "200",
            Request: new JsonObject { ["email"] = "anna.k@example.com", ["password"] = "Sunny-Meadow-42" },
            Response: TokenPair()),
        [GoogleSignInEndpoint.Name] = new(
            "200",
            Request: new JsonObject
            {
                ["idToken"] = "<Google ID token: the compact JWS that Google Identity Services returned>",
                ["nonceVerifier"] = "<43 base64url characters: the random secret whose SHA-256 hash was the nonce>",
            },
            Response: TokenPair()),
        [ListUsersEndpoint.Name] = new(
            "200",
            Request: null,
            Response: new JsonObject
            {
                ["items"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = "6a1c3f7e-2b54-4d0a-9f3e-0c8d1e2f3a4b",
                        ["email"] = "ben@gmail.com",
                        ["roles"] = new JsonArray("User", "Moderator"),
                        ["staffEligibility"] = "Eligible",
                        ["signInMethods"] = new JsonArray("google"),
                        ["createdAt"] = "2026-10-04T12:00:00+00:00",
                    },
                    new JsonObject
                    {
                        ["id"] = "0d9e8f7a-6b5c-4d3e-8f2a-1b0c9d8e7f6a",
                        ["email"] = "anna.k@example.com",
                        ["roles"] = new JsonArray("User"),
                        ["staffEligibility"] = "EmailNotVerified",
                        ["signInMethods"] = new JsonArray("password"),
                        ["createdAt"] = "2026-10-05T09:30:00+00:00",
                    }),
                ["page"] = 1,
                ["pageSize"] = 20,
                ["total"] = 2,
            }),
        [GrantRoleEndpoint.Name] = new(
            "200",
            Request: new JsonObject { ["role"] = "Moderator" },
            Response: new JsonObject
            {
                ["id"] = "6a1c3f7e-2b54-4d0a-9f3e-0c8d1e2f3a4b",
                ["roles"] = new JsonArray("User", "Moderator"),
            }),
        [RevokeRoleEndpoint.Name] = new(
            "200",
            Request: null,
            Response: new JsonObject
            {
                ["id"] = "6a1c3f7e-2b54-4d0a-9f3e-0c8d1e2f3a4b",
                ["roles"] = new JsonArray("User"),
            }),
        [RefreshEndpoint.Name] = new(
            "200",
            Request: new JsonObject { ["refreshToken"] = RefreshTokenPlaceholder },
            Response: TokenPair()),
        [LogoutEndpoint.Name] = new(
            "204",
            Request: new JsonObject { ["refreshToken"] = RefreshTokenPlaceholder },
            Response: null),
        [MeEndpoint.Name] = new(
            "200",
            Request: null,
            Response: new JsonObject
            {
                ["id"] = UserId,
                ["email"] = "anna.k@example.com",
                ["roles"] = new JsonArray("User"),
                ["createdAt"] = "2026-10-04T12:00:00+00:00",
                ["emailVerified"] = true,
                ["accountRemovalDueAt"] = null,
            }),
        [EmailVerificationEndpoints.ConfirmName] = new(
            "200",
            Request: new JsonObject { ["token"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" },
            Response: new JsonObject { ["result"] = "Verified" }),
        [EmailVerificationEndpoints.ResendName] = new(
            "202",
            Request: null,
            Response: new JsonObject { ["result"] = "Sent" }),
        [AccountDeletionEndpoints.InfoName] = new(
            "200",
            Request: null,
            Response: new JsonObject { ["reauthentication"] = "Password", ["blockedReason"] = null }),
        [AccountDeletionEndpoints.DeleteName] = new(
            "200",
            Request: new JsonObject { ["password"] = "Sunny-Meadow-42" },
            Response: new JsonObject { ["deletedAt"] = "2026-10-27T10:15:00+00:00", ["dataErasure"] = "Completed" }),
        [JwksEndpoint.Name] = new(
            "200",
            Request: null,
            Response: new JsonObject
            {
                ["keys"] = new JsonArray(new JsonObject
                {
                    ["kty"] = "RSA",
                    ["use"] = "sig",
                    ["alg"] = "RS256",
                    ["kid"] = "<RFC 7638 thumbprint of the key>",
                    ["n"] = "<RSA modulus, base64url>",
                    ["e"] = "AQAB",
                }),
            }),
    }.ToFrozenDictionary();

    /// <summary>Success statuses beyond the main one of an operation, when the endpoint documents more than one.</summary>
    private static readonly FrozenDictionary<string, AdditionalResponse> _additional = new Dictionary<string, AdditionalResponse>
    {
        [EmailVerificationEndpoints.ResendName] = new("200", "The account is verified already: no mail was sent", new JsonObject { ["result"] = "AlreadyVerified" }),
    }.ToFrozenDictionary();

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.OperationId is null || !_examples.TryGetValue(operation.OperationId, out var example))
        {
            return Task.CompletedTask;
        }

        AddExample(operation.RequestBody?.Content, example.Request, "A request body");

        if (operation.Responses is not null && operation.Responses.TryGetValue(example.ResponseStatus, out var response))
        {
            AddExample(response.Content, example.Response, "A successful response");
        }

        if (_additional.TryGetValue(operation.OperationId, out var more) && operation.Responses is not null && operation.Responses.TryGetValue(more.Status, out var moreResponse))
        {
            AddExample(moreResponse.Content, more.Value, more.Summary);
        }

        return Task.CompletedTask;
    }

    private static JsonObject TokenPair() => new()
    {
        ["access_token"] = AccessTokenPlaceholder,
        ["token_type"] = "Bearer",
        ["expires_in"] = 900,
        ["refresh_token"] = RefreshTokenPlaceholder,
        ["refresh_token_expires_in"] = 1209600,
    };

    private static void AddExample(IDictionary<string, OpenApiMediaType>? content, JsonNode? value, string summary)
    {
        if (value is null || content is null || !content.TryGetValue(JsonMediaType, out var mediaType))
        {
            return;
        }

        mediaType.Examples ??= new Dictionary<string, IOpenApiExample>();
        mediaType.Examples[ExampleName] = new OpenApiExample { Summary = summary, Value = value.DeepClone() };
    }

    private sealed record AdditionalResponse(string Status, string Summary, JsonNode Value);

    private sealed record OperationExample(string ResponseStatus, JsonNode? Request, JsonNode? Response);
}
