using System.Text.Json.Nodes;
using Auth.Api.Features;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Hosting;
using Auth.Api.Hosting.OpenApi;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The OpenAPI 3.0 document with Google sign-in enabled: ten operations, the Google operation documented like the others
/// (summary, description, request and response examples, every status code, headers) and still open to anonymous callers.
/// </summary>
public sealed class GoogleOpenApiDocumentTests : IAsyncLifetime
{
    private const string Path = "/api/auth/google";

    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
        var mappedDataSources = new List<EndpointDataSource>();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Google:Enabled"] = "true",
                ["Authentication:Google:ClientId"] = TestGoogleTokens.ClientId,
            })
            .Build();
        await using var app = TestApp.Create(Environments.Development, services =>
        {
            services.AddAuthGoogle(configuration);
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

    private JsonNode Operation() => _document["paths"]![Path]!["post"]!;

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void Document_WithGoogleEnabled_ListsElevenPathsIncludingTheGoogleOne()
    {
        var paths = _document["paths"]!.AsObject().Select(pair => pair.Key).ToList();

        paths.Count.ShouldBe(13); // FEAT-013 added the two e-mail verification paths
        paths.ShouldContain(Path);
        _document["openapi"]!.GetValue<string>().ShouldStartWith("3.0");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S11")]
    public void Operation_Google_HasSummaryDescriptionOperationIdAndTag()
    {
        var operation = Operation();

        operation["operationId"]!.GetValue<string>().ShouldBe("GoogleSignIn");
        operation["summary"]!.GetValue<string>().ShouldBe("Sign in with Google");
        operation["description"]!.GetValue<string>().Length.ShouldBeGreaterThan(200);
        operation["tags"]!.AsArray().Select(tag => tag!.GetValue<string>()).ShouldBe(["Auth"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S11")]
    public void Operation_Google_IsAnonymousAndNeedsNoBearerToken()
    {
        // Anonymous: the explicit "no authentication" requirement [{}], never the Bearer scheme.
        (Operation()["security"] is JsonArray s && s.Any(r => r is JsonObject o && o.ContainsKey("Bearer"))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public void Operation_Google_HasARequiredBodyWithAnExampleAndTheTwoRequiredNonNullFields()
    {
        var body = Operation()["requestBody"]!;
        var schema = _document["components"]!["schemas"]!["GoogleSignInRequest"]!;

        body["required"]!.GetValue<bool>().ShouldBeTrue();
        body["content"]!["application/json"]!["examples"]!["Example"]!["value"]!["idToken"].ShouldNotBeNull();
        body["content"]!["application/json"]!["examples"]!["Example"]!["value"]!["nonceVerifier"].ShouldNotBeNull();
        schema["required"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["idToken", "nonceVerifier"], ignoreOrder: true);
        foreach (var property in new[] { "idToken", "nonceVerifier" })
        {
            schema["properties"]![property]!["type"]!.GetValue<string>().ShouldBe("string");
            schema["properties"]![property]!["nullable"].ShouldBeNull();
            schema["properties"]![property]!["description"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        }

        schema["properties"]!.AsObject().Select(pair => pair.Key).ShouldBe(["idToken", "nonceVerifier"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public void Operation_Google_ReturnsTheSameTokenResponseAsLoginWithAnExample()
    {
        var content = Operation()["responses"]!["200"]!["content"]!["application/json"]!;

        content["schema"]!["$ref"]!.GetValue<string>().ShouldBe("#/components/schemas/TokenResponse");
        content["examples"]!["Example"]!["value"]!["token_type"]!.GetValue<string>().ShouldBe("Bearer");
        content["examples"]!["Example"]!["value"]!["expires_in"]!.GetValue<int>().ShouldBe(900);
    }

    [Theory]
    [InlineData("400")]
    [InlineData("401")]
    [InlineData("409")]
    [InlineData("413")]
    [InlineData("415")]
    [InlineData("429")]
    [InlineData("503")]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Operation_Google_ErrorCodesAreDocumentedWithAProblemJsonExample(string status)
    {
        var content = Operation()["responses"]![status]!["content"]!["application/problem+json"]!;

        content["examples"]!.AsObject().ShouldNotBeEmpty(status);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void Operation_Google_401DocumentsBothTextsAndTheGenericOneFirst()
    {
        var examples = Operation()["responses"]!["401"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();

        examples["GoogleSignInFailed"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("Google sign-in failed.");
        examples["GoogleEmailNotVerified"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("Your Google email address is not verified.");
        examples["GoogleSignInFailed"]!["value"]!["traceId"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S3")]
    public void Operation_Google_409DocumentsEveryConflictWithItsExactText()
    {
        var examples = Operation()["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();

        examples["GoogleLinkNotAllowed"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("This email address cannot be linked automatically. Sign in with your password.");
        examples["GoogleSubjectConflict"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("This Google account cannot be used to sign in to this account.");
        examples["GoogleSignInConflict"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("The sign-in conflicted with another request. Please try again.");
        examples.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public void Operation_Google_503HasTheTextAndDocumentsTheRetryAfterHeader()
    {
        var response = Operation()["responses"]!["503"]!;

        response["content"]!["application/problem+json"]!["examples"]!["GoogleUnavailable"]!["value"]!["detail"]!.GetValue<string>()
            .ShouldBe("Google sign-in is temporarily unavailable.");
        response["headers"]!["Retry-After"]!["schema"]!["type"]!.GetValue<string>().ShouldBe("integer");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Operation_Google_429DocumentsTheRetryAfterHeader()
    {
        Operation()["responses"]!["429"]!["headers"]!["Retry-After"]!["schema"]!["type"]!.GetValue<string>().ShouldBe("integer");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S5")]
    public void Document_WithGoogle_ContainsNoRealTokenClientSecretOrKey()
    {
        var text = _document.ToJsonString();

        System.Text.RegularExpressions.Regex.IsMatch(text, @"eyJ[A-Za-z0-9_-]{10,}\.").ShouldBeFalse();
        text.ShouldNotContain("PRIVATE KEY");
        text.ShouldNotContain("client_secret", Shouldly.Case.Insensitive);
        text.ShouldNotContain("GOCSPX");
        text.ShouldNotContain(TestGoogleTokens.ClientId);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S11")]
    public void Document_OnlyLogoutMeAndTheAdminOperationsRequireTheBearerTokenEvenWithGoogle()
    {
        var secured = _document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(operation => (path: path.Key, node: operation.Value!)))
            .Where(item => item.node["security"] is JsonArray s && s.Any(r => r is JsonObject o && o.ContainsKey("Bearer")))
            .Select(item => item.path)
            .Distinct()
            .ToList();

        secured.ShouldBe(
            ["/api/auth/logout", "/api/auth/me", "/api/auth/users", "/api/auth/users/{userId}/roles", "/api/auth/users/{userId}/roles/{role}", "/api/auth/me/deletion", "/api/auth/me/email-verification"],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public void ProblemExampleTransformer_ExposesTheGoogleTextsAsConstants()
    {
        Problems.GoogleSignInFailedDetail.ShouldBe("Google sign-in failed.");
        Problems.GoogleUnavailableDetail.ShouldBe("Google sign-in is temporarily unavailable.");
        ProblemResponseExamplesOperationTransformer.AdditionalExamples("401", "Login").ShouldBeEmpty();
        ProblemResponseExamplesOperationTransformer.AdditionalExamples("401", GoogleSignInEndpoint.Name).Count().ShouldBe(1);
    }
}
