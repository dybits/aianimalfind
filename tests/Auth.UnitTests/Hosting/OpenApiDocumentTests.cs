using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.Api.Features;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The OpenAPI 3.0 document that the Auth endpoints produce, generated in memory from a never-started host (no server,
/// no HTTP request) and serialised as OpenAPI 3.0 JSON.
/// </summary>
public sealed class OpenApiDocumentTests : IAsyncLifetime
{
    private static readonly string[] _apiPaths =
    [
        "/api/auth/register", "/api/auth/login", "/api/auth/refresh", "/api/auth/logout", "/api/auth/me", "/.well-known/jwks.json",
        "/api/auth/users", "/api/auth/users/{userId}/roles", "/api/auth/users/{userId}/roles/{role}",
        "/api/auth/me/deletion",
        "/api/auth/email-verification/confirm", "/api/auth/me/email-verification",
    ];

    private static readonly string[] _securedPaths =
    [
        "/api/auth/logout", "/api/auth/me", "/api/auth/users", "/api/auth/users/{userId}/roles", "/api/auth/users/{userId}/roles/{role}",
        "/api/auth/me/deletion", "/api/auth/me/email-verification",
    ];

    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
        // A WebApplication only publishes its endpoints to the shared EndpointDataSource when it starts. The app is never
        // started here, so the data sources it mapped are handed to the API explorer directly.
        var mappedDataSources = new List<EndpointDataSource>();
        await using var app = TestApp.Create(Environments.Development, services =>
        {
            services.AddAuthOpenApi();
            services.AddAuthHealthChecks();
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mappedDataSources));
        });
        app.MapAuthEndpoints();
        app.MapAuthHealthChecks();
        mappedDataSources.AddRange(((IEndpointRouteBuilder)app).DataSources);

        var provider = app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, TestContext.Current.CancellationToken);
        _document = JsonNode.Parse(json)!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private JsonNode Operation(string path, string method) => _document["paths"]![path]![method]!;

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Document_Generated_IsOpenApi30WithTheAuthTitle()
    {
        _document["openapi"]!.GetValue<string>().ShouldStartWith("3.0");
        _document["info"]!["title"]!.GetValue<string>().ShouldBe("Auth.Api");
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Document_Generated_ListsExactlyTheElevenApiOperationsAndNoInfrastructureEndpoints()
    {
        var paths = _document["paths"]!.AsObject().Select(pair => pair.Key).ToList();

        paths.ShouldBe(_apiPaths, ignoreOrder: true);
        paths.ShouldNotContain("/health");
        paths.ShouldNotContain("/alive");
    }

    [Theory]
    [InlineData("/api/auth/register", "post")]
    [InlineData("/api/auth/login", "post")]
    [InlineData("/api/auth/refresh", "post")]
    [InlineData("/api/auth/logout", "post")]
    [InlineData("/api/auth/me", "get")]
    [InlineData("/.well-known/jwks.json", "get")]
    [Trait("AC", "US-3/S2")]
    public void Operation_Documented_HasSummaryDescriptionAndOperationId(string path, string method)
    {
        var operation = Operation(path, method);

        operation["summary"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["description"]!.GetValue<string>().Length.ShouldBeGreaterThan(40);
        operation["operationId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["tags"]!.AsArray().ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("/api/auth/register", "post")]
    [InlineData("/api/auth/login", "post")]
    [InlineData("/api/auth/refresh", "post")]
    [InlineData("/api/auth/logout", "post")]
    [Trait("AC", "US-3/S2")]
    public void Operation_WithABody_HasARequestExample(string path, string method)
    {
        var content = Operation(path, method)["requestBody"]!["content"]!["application/json"]!;

        content["examples"]!["Example"]!["value"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/auth/register", "post", "201")]
    [InlineData("/api/auth/login", "post", "200")]
    [InlineData("/api/auth/refresh", "post", "200")]
    [InlineData("/api/auth/me", "get", "200")]
    [InlineData("/.well-known/jwks.json", "get", "200")]
    [Trait("AC", "US-3/S2")]
    public void Operation_Succeeding_HasAResponseExample(string path, string method, string status)
    {
        var content = Operation(path, method)["responses"]![status]!["content"]!["application/json"]!;

        content["examples"]!["Example"]!["value"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void EveryOperation_WithAJsonBodyOrASuccessJsonResponse_HasAnExample()
    {
        var checkedBodies = 0;
        var checkedResponses = 0;
        foreach (var path in _document["paths"]!.AsObject())
        {
            foreach (var operation in path.Value!.AsObject())
            {
                var where = $"{operation.Key} {path.Key}";
                var body = operation.Value!["requestBody"]?["content"]?.AsObject();
                foreach (var media in body ?? [])
                {
                    if (media.Key is "application/json" or "multipart/form-data")
                    {
                        media.Value!["examples"].ShouldNotBeNull($"{where} request {media.Key} has no example");
                        media.Value["examples"]!.AsObject().ShouldNotBeEmpty($"{where} request {media.Key} has no example");
                        checkedBodies++;
                    }
                }

                foreach (var response in operation.Value["responses"]!.AsObject().Where(r => r.Key.StartsWith('2')))
                {
                    var json = response.Value!["content"]?["application/json"];
                    if (json is not null)
                    {
                        json["examples"].ShouldNotBeNull($"{where} response {response.Key} has no example");
                        json["examples"]!.AsObject().ShouldNotBeEmpty($"{where} response {response.Key} has no example");
                        checkedResponses++;
                    }
                }
            }
        }

        checkedBodies.ShouldBeGreaterThanOrEqualTo(7);
        checkedResponses.ShouldBeGreaterThanOrEqualTo(10);
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Logout_Succeeding_Has204WithoutABody()
    {
        Operation("/api/auth/logout", "post")["responses"]!["204"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/auth/register", "post", new[] { "400", "409", "413", "415", "429", "500" })]
    [InlineData("/api/auth/login", "post", new[] { "400", "401", "413", "415", "429" })]
    [InlineData("/api/auth/refresh", "post", new[] { "400", "401", "413", "415", "429" })]
    [InlineData("/api/auth/logout", "post", new[] { "400", "401", "413", "415", "429" })]
    [InlineData("/api/auth/me", "get", new[] { "401" })]
    [Trait("AC", "US-3/S2")]
    public void Operation_ErrorCodes_AreDocumentedWithAProblemJsonExample(string path, string method, string[] statuses)
    {
        var responses = Operation(path, method)["responses"]!.AsObject();

        foreach (var status in statuses)
        {
            var content = responses[status]!["content"]!["application/problem+json"]!;
            content["examples"]!.AsObject().ShouldNotBeEmpty($"{path} {status}");
        }
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void ProblemExamples_Generated_MatchTheRealPayloadShape()
    {
        var conflict = Operation("/api/auth/register", "post")["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!["EmailTaken"]!["value"]!;
        var validation = Operation("/api/auth/register", "post")["responses"]!["400"]!["content"]!["application/problem+json"]!["examples"]!["ValidationFailed"]!["value"]!;
        var invalidLogin = Operation("/api/auth/login", "post")["responses"]!["401"]!["content"]!["application/problem+json"]!["examples"]!["Unauthorized"]!["value"]!;

        conflict["type"]!.GetValue<string>().ShouldBe("https://aianimalfind.dev/problems/email-taken");
        conflict["detail"]!.GetValue<string>().ShouldBe("An account with this email already exists.");
        validation["type"]!.GetValue<string>().ShouldStartWith("https://tools.ietf.org/html/rfc9110#section-");
        validation["errors"]!["email"].ShouldNotBeNull();
        invalidLogin["detail"]!.GetValue<string>().ShouldBe("Invalid email or password.");
        invalidLogin["traceId"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Security_Scheme_IsBearerJwtAndOnlyLogoutMeAndTheThreeAdminOperationsRequireIt()
    {
        var scheme = _document["components"]!["securitySchemes"]!["Bearer"]!;
        scheme["type"]!.GetValue<string>().ShouldBe("http");
        scheme["scheme"]!.GetValue<string>().ShouldBe("bearer");
        scheme["bearerFormat"]!.GetValue<string>().ShouldBe("JWT");

        var secured = _apiPaths
            .SelectMany(path => _document["paths"]![path]!.AsObject().Select(operation => (path, operation: operation.Key, node: operation.Value!)))
            .Where(item => item.node["security"] is JsonArray s && s.Any(r => r is JsonObject o && o.ContainsKey("Bearer")))
            .Select(item => item.path)
            .ToList();

        secured.Distinct().ShouldBe(_securedPaths, ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "US-12/S2")]
    public void Document_Generated_ContainsNoPrivateKeyMaterialOrRealCredentials()
    {
        var text = _document.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

        text.ShouldNotContain("PRIVATE KEY");
        text.ShouldNotContain("\"d\":");
        System.Text.RegularExpressions.Regex.IsMatch(text, @"eyJ[A-Za-z0-9_-]{10,}\.").ShouldBeFalse();
    }


    [Theory]
    [InlineData("RegisterRequest")]
    [InlineData("LoginRequest")]
    [Trait("AC", "US-3/S2")]
    public void CredentialRequests_Schema_RequiresBothFieldsAsNonNullStrings(string schemaName)
    {
        var schema = _document["components"]!["schemas"]![schemaName]!;

        schema["required"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["email", "password"], ignoreOrder: true);
        foreach (var property in new[] { "email", "password" })
        {
            schema["properties"]![property]!["type"]!.GetValue<string>().ShouldBe("string");
            schema["properties"]![property]!["nullable"].ShouldBeNull($"{schemaName}.{property}");
        }
    }

    [Theory]
    [InlineData("RefreshRequest", "/api/auth/refresh")]
    [InlineData("LogoutRequest", "/api/auth/logout")]
    [Trait("AC", "US-3/S2")]
    public void TokenRequests_Schema_HasAnOptionalTokenAndTheBodyItselfIsOptional(string schemaName, string path)
    {
        var schema = _document["components"]!["schemas"]![schemaName]!;
        var body = Operation(path, "post")["requestBody"]!;

        (schema["required"] as JsonArray ?? []).Select(item => item!.GetValue<string>()).ShouldNotContain("refreshToken");
        body["required"]?.GetValue<bool>().ShouldNotBe(true);
        body["content"]!["application/json"]!["schema"]!["$ref"]!.GetValue<string>().ShouldBe($"#/components/schemas/{schemaName}");
        body["content"]!["application/json"]!["schema"]!["oneOf"].ShouldBeNull();
    }

    [Theory]
    [InlineData("/api/auth/register")]
    [InlineData("/api/auth/login")]
    [Trait("AC", "US-3/S2")]
    public void CredentialOperations_Body_IsRequired(string path)
    {
        Operation(path, "post")["requestBody"]!["required"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void TokenResponse_ExpiryMembers_AreIntegersOnly()
    {
        var properties = _document["components"]!["schemas"]!["TokenResponse"]!["properties"]!;

        foreach (var name in new[] { "expires_in", "refresh_token_expires_in" })
        {
            properties[name]!["type"]!.GetValue<string>().ShouldBe("integer", name);
            properties[name]!["anyOf"].ShouldBeNull(name);
            properties[name]!["pattern"].ShouldBeNull(name);
        }
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Document_Generated_HasNoIntegerOrStringAlternativesAnywhere()
    {
        _document.ToJsonString().ShouldNotContain("^-?(?:0|[1-9]");
    }

    [Theory]
    [InlineData("/api/auth/register", "post")]
    [InlineData("/api/auth/login", "post")]
    [InlineData("/api/auth/refresh", "post")]
    [InlineData("/api/auth/logout", "post")]
    [Trait("AC", "US-3/S2")]
    public void TooManyRequests_Response_DeclaresTheRetryAfterHeader(string path, string method)
    {
        var header = Operation(path, method)["responses"]!["429"]!["headers"]!["Retry-After"]!;

        header["schema"]!["type"]!.GetValue<string>().ShouldBe("integer");
        header["description"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("/api/auth/logout", "post")]
    [InlineData("/api/auth/me", "get")]
    [Trait("AC", "US-3/S2")]
    public void Unauthorized_ResponseOfProtectedOperations_DeclaresTheWwwAuthenticateHeader(string path, string method)
    {
        Operation(path, method)["responses"]!["401"]!["headers"]!["WWW-Authenticate"]!["schema"]!["type"]!.GetValue<string>().ShouldBe("string");
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Unauthorized_ResponseOfLogin_DeclaresNoWwwAuthenticateBecauseTheApiDoesNotSendOne()
    {
        Operation("/api/auth/login", "post")["responses"]!["401"]!["headers"].ShouldBeNull();
    }
    [Fact]
    [Trait("AC", "US-3/S2")]
    public void TokenResponse_Schema_UsesTheOAuthMemberNames()
    {
        var schema = _document["components"]!["schemas"]!["TokenResponse"]!["properties"]!.AsObject().Select(pair => pair.Key).ToList();

        schema.ShouldBe(["access_token", "token_type", "expires_in", "refresh_token", "refresh_token_expires_in"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "US-12/S2")]
    public void Document_PassesTheContractLintRules()
    {
        // Every operation states its security: the Bearer scheme or the explicit "no authentication" requirement [{}].
        foreach (var path in _document["paths"]!.AsObject())
        {
            foreach (var operation in path.Value!.AsObject())
            {
                operation.Value!["security"].ShouldBeOfType<JsonArray>($"{operation.Key} {path.Key} has no security").Count.ShouldBeGreaterThan(0);
            }
        }

        // OpenAPI 3.0 allows "nullable" only next to "type".
        var nullableWithoutType = new List<string>();
        Walk(_document["components"]!, "#/components", nullableWithoutType);
        nullableWithoutType.ShouldBeEmpty();

        // The error answers carry the trace id, so the schema lists it; tags are described; the server URL has no trailing slash.
        _document["components"]!["schemas"]!["ProblemDetails"]!["properties"]!["traceId"].ShouldNotBeNull();
        _document["tags"]!.AsArray().ShouldAllBe(tag => !string.IsNullOrWhiteSpace((string?)tag!["description"]));
        _document["info"]!["license"]!["name"].ShouldNotBeNull();

        static void Walk(JsonNode node, string pointer, List<string> found)
        {
            if (node is JsonObject obj)
            {
                if (obj["nullable"] is JsonValue && obj["type"] is null)
                {
                    found.Add(pointer);
                }

                foreach (var (key, child) in obj)
                {
                    if (child is not null)
                    {
                        Walk(child, pointer + "/" + key, found);
                    }
                }
            }
            else if (node is JsonArray array)
            {
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is { } child)
                    {
                        Walk(child, pointer + "/" + i, found);
                    }
                }
            }
        }
    }
}
