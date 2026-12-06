using System.Text.Json.Nodes;
using Auth.Api.Features;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The three role management operations in the generated OpenAPI 3.0 document: documented like the others (summary, description,
/// request and response examples, every status code with a problem example) and protected by the Bearer scheme.
/// </summary>
public sealed class UsersOpenApiDocumentTests : IAsyncLifetime
{
    private const string ListPath = "/api/auth/users";
    private const string GrantPath = "/api/auth/users/{userId}/roles";
    private const string RevokePath = "/api/auth/users/{userId}/roles/{role}";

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

    private JsonNode Operation(string path, string method) => _document["paths"]![path]![method]!;

    public static TheoryData<string, string> Operations() => new()
    {
        { ListPath, "get" },
        { GrantPath, "post" },
        { RevokePath, "delete" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void Operation_HasSummaryDescriptionOperationIdAndTheUsersTag(string path, string method)
    {
        var operation = Operation(path, method);

        operation["operationId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["summary"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["description"]!.GetValue<string>().Length.ShouldBeGreaterThan(300);
        operation["tags"]!.AsArray().Select(tag => tag!.GetValue<string>()).ShouldBe(["Users"]);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    [Trait("AC", "FEAT-003/US-5/S9")]
    public void Operation_RequiresTheBearerScheme(string path, string method)
    {
        var security = Operation(path, method)["security"]!.AsArray();

        security.Count.ShouldBe(1);
        security[0]!.AsObject().Select(pair => pair.Key).ShouldBe(["Bearer"]);
    }

    [Theory]
    [InlineData(ListPath, "get", new[] { "200", "400", "401", "403", "429" })]
    [InlineData(GrantPath, "post", new[] { "200", "400", "401", "403", "404", "409", "413", "415", "429" })]
    [InlineData(RevokePath, "delete", new[] { "200", "400", "401", "403", "404", "409", "429" })]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void Operation_DocumentsEveryStatusCode_EachErrorWithAProblemJsonExample(string path, string method, string[] codes)
    {
        var responses = Operation(path, method)["responses"]!.AsObject();

        responses.Select(pair => pair.Key).ShouldBe(codes, ignoreOrder: true);
        foreach (var code in codes.Where(code => code != "200"))
        {
            responses[code]!["content"]!["application/problem+json"]!["examples"]!.AsObject().ShouldNotBeEmpty(code);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void Grant_HasARequiredBodyWithAnExampleAndTheRoleAsTheOnlyRequiredNonNullField()
    {
        var operation = Operation(GrantPath, "post");
        var schema = _document["components"]!["schemas"]!["GrantRoleRequest"]!;

        operation["requestBody"]!["required"]!.GetValue<bool>().ShouldBeTrue();
        operation["requestBody"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!["role"]!.GetValue<string>().ShouldBe("Moderator");
        schema["required"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["role"]);
        schema["properties"]!.AsObject().Select(pair => pair.Key).ShouldBe(["role"]);
        schema["properties"]!["role"]!["type"]!.GetValue<string>().ShouldBe("string");
        schema["properties"]!["role"]!["nullable"].ShouldBeNull();
        schema["properties"]!["role"]!["description"]!.GetValue<string>().ShouldContain("Moderator");
    }

    [Theory]
    [InlineData(GrantPath, "post")]
    [InlineData(RevokePath, "delete")]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void RoleOperation_200_ReturnsTheIdAndTheRolesWithAnExample(string path, string method)
    {
        var content = Operation(path, method)["responses"]!["200"]!["content"]!["application/json"]!;

        content["schema"]!["$ref"]!.GetValue<string>().ShouldBe("#/components/schemas/UserRolesResponse");
        content["examples"]!["Example"]!["value"]!["id"].ShouldNotBeNull();
        content["examples"]!["Example"]!["value"]!["roles"]!.AsArray().Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S1")]
    public void List_200_ReturnsAPageWithoutAnySecretMemberAndHasAnExample()
    {
        var content = Operation(ListPath, "get")["responses"]!["200"]!["content"]!["application/json"]!;
        var item = content["examples"]!["Example"]!["value"]!["items"]![0]!.AsObject();

        item.Select(pair => pair.Key).ShouldBe(["id", "email", "roles", "staffEligibility", "signInMethods", "createdAt"], ignoreOrder: true);
        content["examples"]!["Example"]!["value"]!.AsObject().Select(pair => pair.Key).ShouldBe(["items", "page", "pageSize", "total"], ignoreOrder: true);
        var schema = _document["components"]!["schemas"]!["UserSummaryResponse"]!["properties"]!.AsObject().Select(pair => pair.Key).ToList();
        schema.ShouldBe(["id", "email", "roles", "staffEligibility", "signInMethods", "createdAt"], ignoreOrder: true);
        _document["components"]!["schemas"]!["UserSummaryResponse"]!["required"]!.AsArray().Select(node => node!.GetValue<string>()).ShouldContain("staffEligibility");
        _document["components"]!["schemas"]!["StaffEligibility"]!["enum"]!.AsArray().Select(node => node!.GetValue<string>())
            .ShouldBe(["Eligible", "EmailNotVerified", "GoogleEmailNotAuthoritative"], ignoreOrder: true);
        content["examples"]!["Example"]!["value"]!["items"]!.AsArray().Select(node => node!["staffEligibility"]!.GetValue<string>())
            .ShouldBe(["Eligible", "EmailNotVerified"]);
        _document["components"]!["schemas"]!["UserSummaryResponse"]!["properties"]!["staffEligibility"]!["$ref"]!.GetValue<string>().ShouldBe("#/components/schemas/StaffEligibility");
        item.ContainsKey("emailProvenByGoogle").ShouldBeFalse();
    }

    /// <summary>The node as JSON text with line breaks in descriptions as LF: XML doc comments carry the source files' line endings (CRLF on Windows, LF in CI).</summary>
    private static string Lf(JsonNode node) => node.ToJsonString().Replace("\\r\\n", "\\n", StringComparison.Ordinal);

    private static List<string> TagNames(JsonNode document) =>
        [.. document["tags"]!.AsArray().Select(tag => tag!["name"]!.GetValue<string>())];

    private static string ContractFile(params string[] parts) =>
        Path.GetFullPath(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", "..", "contracts", .. parts]));

    [Fact]
    [Trait("AC", "FEAT-030/US-2/S1")]
    public void CommittedJson_CarriesStaffEligibilityNotEmailProvenByGoogle_AndMatchesTheGeneratedUserOperations()
    {
        var text = File.ReadAllText(ContractFile("openapi", "auth.v1.json"));
        var committed = JsonNode.Parse(text)!;

        text.ShouldContain("staffEligibility");
        text.ShouldNotContain("emailProvenByGoogle");
        committed["components"]!["schemas"]!["StaffEligibility"]!["enum"]!.ToJsonString().ShouldBe(_document["components"]!["schemas"]!["StaffEligibility"]!["enum"]!.ToJsonString());
        // The whole schema set is pinned (not only the users schemas). The test host runs with Google sign-in off, so that one request schema is absent there.
        var committedSchemas = committed["components"]!["schemas"]!.AsObject().Where(pair => pair.Key != "GoogleSignInRequest").ToList();
        var generatedSchemas = _document["components"]!["schemas"]!.AsObject().Select(pair => pair).ToList();
        committedSchemas.Select(pair => pair.Key).ShouldBe(generatedSchemas.Select(pair => pair.Key), ignoreOrder: true);
        foreach (var pair in generatedSchemas)
        {
            Lf(committed["components"]!["schemas"]![pair.Key]!).ShouldBe(Lf(pair.Value!), $"schema {pair.Key}: run the OpenAPI export and contracts/build-docs.ps1 after changing a DTO");
        }

        // The order of the tags follows the endpoint mapping order, which differs between the test host and the real host: compare as a set.
        TagNames(committed).ShouldBe(TagNames(_document), ignoreOrder: true);
        foreach (var (path, method) in new[] { (ListPath, "get"), (GrantPath, "post"), (RevokePath, "delete") })
        {
            Lf(committed["paths"]![path]![method]!).ShouldBe(Lf(_document["paths"]![path]![method]!), "run the OpenAPI export and contracts/build-docs.ps1 after changing an endpoint");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-2/S1")]
    public void CommittedYamlAndReferencePage_DescribeStaffEligibility()
    {
        var yaml = File.ReadAllText(ContractFile("openapi", "auth.v1.yaml"));
        var html = File.ReadAllText(ContractFile("reference", "auth.html"));

        yaml.ShouldContain("staffEligibility");
        yaml.ShouldNotContain("emailProvenByGoogle");
        html.ShouldContain("staffEligibility");
        html.ShouldNotContain("emailProvenByGoogle");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void List_DocumentsTheFourQueryParametersAndTheirLimits()
    {
        var parameters = Operation(ListPath, "get")["parameters"]!.AsArray();

        parameters.Select(parameter => parameter!["name"]!.GetValue<string>()).ShouldBe(["email", "role", "page", "pageSize"], ignoreOrder: true);
        parameters.ShouldAllBe(parameter => parameter!["in"]!.GetValue<string>() == "query");
        parameters.ShouldAllBe(parameter => parameter!["required"] == null || !parameter["required"]!.GetValue<bool>());
        parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "email")!["description"]!.GetValue<string>().ShouldContain("3");
        parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "pageSize")!["description"]!.GetValue<string>().ShouldContain("50");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public void Revoke_409ShowsTheLastAdminTextAndGrant409TheEligibilityText()
    {
        var revoke = Operation(RevokePath, "delete")["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!;
        var grant = Operation(GrantPath, "post")["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!;

        revoke["LastAdmin"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("The last Admin cannot be removed.");
        grant["RoleNotEligible"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("The user's email address is not proven: it must be verified with the link we sent, or come from a Google sign-in that Google vouches for.");
        grant["RoleChangeInProgress"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("Another role change is in progress. Try again.");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S5")]
    public void Grant_404ShowsTheUserNotFoundText()
    {
        var example = Operation(GrantPath, "post")["responses"]!["404"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Single().Value!;

        example["value"]!["detail"]!.GetValue<string>().ShouldBe("User not found.");
        example["value"]!["status"]!.GetValue<int>().ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S4")]
    public void Grant_400ShowsTheRoleFieldError()
    {
        var example = Operation(GrantPath, "post")["responses"]!["400"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().First().Value!;

        example["value"]!["errors"]!["role"]![0]!.GetValue<string>().ShouldBe("Role must be Moderator or Admin.");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void Every429_DocumentsTheRetryAfterHeader()
    {
        foreach (var (path, method) in new[] { (ListPath, "get"), (GrantPath, "post"), (RevokePath, "delete") })
        {
            Operation(path, method)["responses"]!["429"]!["headers"]!["Retry-After"].ShouldNotBeNull(path);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S4")]
    public void RoleOperationDescriptions_StateTheFifteenMinuteWindow()
    {
        foreach (var (path, method) in new[] { (GrantPath, "post"), (RevokePath, "delete") })
        {
            Operation(path, method)["description"]!.GetValue<string>().ShouldContain("at most 15 minutes");
        }
    }
}
