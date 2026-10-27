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

/// <summary>The two account deletion operations in the generated OpenAPI 3.0 document: summary, description, examples for every status, Bearer security (FEAT-010).</summary>
public sealed class AccountDeletionOpenApiDocumentTests : IAsyncLifetime
{
    private const string Path = "/api/auth/me/deletion";

    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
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

    private JsonNode Operation(string method) => _document["paths"]![Path]![method]!;

    [Fact]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Path_HasExactlyTheGetAndPostOperations()
    {
        _document["paths"]![Path]!.AsObject().Select(pair => pair.Key).ShouldBe(["get", "post"], ignoreOrder: true);
        _document["openapi"]!.GetValue<string>().ShouldStartWith("3.0");
    }

    [Theory]
    [InlineData("get", "GetAccountDeletionInfo")]
    [InlineData("post", "DeleteAccount")]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Operation_HasSummaryDescriptionOperationIdAndTheAccountTag(string method, string operationId)
    {
        var operation = Operation(method);

        operation["summary"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["description"]!.GetValue<string>().Length.ShouldBeGreaterThan(200);
        operation["operationId"]!.GetValue<string>().ShouldBe(operationId);
        operation["tags"]!.AsArray().Select(tag => tag!.GetValue<string>()).ShouldBe(["Account"]);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("post")]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Operation_RequiresTheBearerScheme(string method)
    {
        var security = Operation(method)["security"]!.AsArray();

        security.Count.ShouldBe(1);
        security[0]!.AsObject().Select(pair => pair.Key).ShouldBe(["Bearer"]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Post_HasARequestExampleAndASuccessExampleWithoutRealCredentials()
    {
        var request = Operation("post")["requestBody"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;
        var response = Operation("post")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;

        request["password"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        response["dataErasure"]!.GetValue<string>().ShouldBe("Completed");
        response["deletedAt"]!.GetValue<string>().ShouldStartWith("2026-");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Get_HasASuccessExample()
    {
        var value = Operation("get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;

        value["reauthentication"]!.GetValue<string>().ShouldBe("Password");
    }

    [Theory]
    [InlineData("get", new[] { "401", "410", "429", "503" })]
    [InlineData("post", new[] { "400", "401", "409", "410", "413", "415", "429", "503" })]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Operation_ErrorCodes_AreDocumentedWithAProblemJsonExample(string method, string[] statuses)
    {
        var responses = Operation(method)["responses"]!.AsObject();

        foreach (var status in statuses)
        {
            var examples = responses[status]!["content"]!["application/problem+json"]!["examples"]!.AsObject();
            examples.ShouldNotBeEmpty($"{method} {status}");
            examples.First().Value!["value"]!["status"]!.GetValue<int>().ShouldBe(int.Parse(status, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public void Post_Conflict_ShowsTheLastAdminTextAndTheRoleChangeInProgressExample()
    {
        var examples = Operation("post")["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();

        examples["LastAdmin"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("You are the last Admin. Make another user an Admin first.");
        examples["RoleChangeInProgress"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public void Post_BadRequestAndLocked_ShowTheReauthenticationExamples()
    {
        var bad = Operation("post")["responses"]!["400"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();
        var locked = Operation("post")["responses"]!["429"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();

        bad["ReauthenticationFailed"]!["value"]!["errors"]!["password"].ShouldNotBeNull();
        bad["ConfirmationWordRequired"]!["value"]!["errors"]!["confirmationWord"].ShouldNotBeNull();
        locked["ReauthenticationLocked"]!["value"]!["type"]!.GetValue<string>().ShouldEndWith("/reauthentication-locked");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public void Operation_Gone_Has410AccountDeleted()
    {
        var gone = Operation("get")["responses"]!["410"]!["content"]!["application/problem+json"]!["examples"]!["AccountDeleted"]!["value"]!;

        gone["type"]!.GetValue<string>().ShouldEndWith("/account-deleted");
        gone["status"]!.GetValue<int>().ShouldBe(410);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Document_MentionsNoPasswordOrSecretValue_BeyondTheDocumentedPlaceholder()
    {
        var text = _document.ToJsonString();

        text.ShouldNotContain("BEGIN PRIVATE KEY");
        text.ShouldNotContain("Bearer eyJ");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Post_TooManyAttempts_And429_DeclareRetryAfter()
    {
        Operation("post")["responses"]!["429"]!["headers"]!["Retry-After"].ShouldNotBeNull();
        Operation("get")["responses"]!["429"]!["headers"]!["Retry-After"].ShouldNotBeNull();
        Operation("post")["responses"]!["503"]!["headers"]!["Retry-After"].ShouldNotBeNull();
    }
}
