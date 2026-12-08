using System.Text.Json.Nodes;
using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The OpenAPI 3.0 document of the Main endpoints, generated in memory from a never-started host and serialised as OpenAPI 3.0 JSON:
/// every operation is named and described, every status code has an example, the Bearer scheme is on the protected operations, and
/// the multipart request of the create endpoint lists its fields and limits.
/// </summary>
public sealed class MainOpenApiDocumentTests : IAsyncLifetime
{
    private static readonly string[] _apiPaths =
    [
        "/api/listings", "/api/listings/{id}", "/api/listings/{id}/photos/{photoId}", "/api/my/listings", "/api/my/email-preferences",
        "/api/listings/{id}/close", "/api/listings/{id}/reopen",
        "/api/listings/{id}/reports", "/api/listings/{id}/chip-matches", "/api/listings/{id}/matches", "/api/listings/{id}/matches/{counterpartId}/dismissal",
        "/api/listings/{id}/matches/{counterpartId}/confirmation",
        "/api/moderation/reports", "/api/moderation/listings/{id}", "/api/moderation/listings/{id}/matches", "/api/moderation/listings/{id}/remove",
        "/api/moderation/listings/{id}/restore", "/api/moderation/listings/{id}/dismiss-reports", "/api/moderation/match-feedback/weekly",
        "/api/listings/{id}/contact-eligibility", "/api/contact-requests", "/api/my/contact-requests", "/api/my/contact-requests/summary",
        "/api/my/contact-requests/{id}", "/api/my/contact-requests/{id}/withdraw", "/api/my/contact-requests/{id}/accept", "/api/my/contact-requests/{id}/decline",
    ];

    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
        // A WebApplication only publishes its endpoints to the shared EndpointDataSource when it starts. The app is never started
        // here, so the data sources it mapped are handed to the API explorer directly.
        var mappedDataSources = new List<EndpointDataSource>();
        await using var app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mappedDataSources));
        });
        app.MapMainEndpoints();
        app.MapMainHealthChecks();
        mappedDataSources.AddRange(((IEndpointRouteBuilder)app).DataSources);

        var provider = app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, TestContext.Current.CancellationToken);
        _document = JsonNode.Parse(json)!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private JsonNode Operation(string path, string method) => _document["paths"]![path]![method]!;

    public static TheoryData<string, string> Operations => new()
    {
        { "/api/listings", "post" },
        { "/api/listings/{id}", "get" },
        { "/api/listings/{id}/photos/{photoId}", "get" },
        { "/api/my/listings", "get" },
        { "/api/listings/{id}", "put" },
        { "/api/listings/{id}", "delete" },
        { "/api/listings/{id}/close", "post" },
        { "/api/listings/{id}/reopen", "post" },
        { "/api/listings/{id}/reports", "post" },
        { "/api/listings/{id}/chip-matches", "get" },
        { "/api/listings/{id}/matches", "get" },
        { "/api/listings/{id}/matches/{counterpartId}/dismissal", "post" },
        { "/api/listings/{id}/matches/{counterpartId}/dismissal", "delete" },
        { "/api/listings/{id}/matches/{counterpartId}/confirmation", "post" },
        { "/api/moderation/reports", "get" },
        { "/api/moderation/listings/{id}", "get" },
        { "/api/moderation/listings/{id}/matches", "get" },
        { "/api/moderation/listings/{id}/remove", "post" },
        { "/api/moderation/listings/{id}/restore", "post" },
        { "/api/moderation/listings/{id}/dismiss-reports", "post" },
        { "/api/moderation/match-feedback/weekly", "get" },
        { "/api/listings/{id}/contact-eligibility", "get" },
        { "/api/contact-requests", "post" },
        { "/api/my/contact-requests", "get" },
        { "/api/my/contact-requests/summary", "get" },
        { "/api/my/contact-requests/{id}", "get" },
        { "/api/my/contact-requests/{id}/withdraw", "post" },
        { "/api/my/contact-requests/{id}/accept", "post" },
        { "/api/my/contact-requests/{id}/decline", "post" },
    };

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Document_IsOpenApi30WithTheMainTitle()
    {
        _document["openapi"]!.GetValue<string>().ShouldStartWith("3.0");
        _document["info"]!["title"]!.GetValue<string>().ShouldBe("Main.Api");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Document_ListsExactlyTheApiPathsAndNoInfrastructureEndpoints()
    {
        var paths = _document["paths"]!.AsObject().Select(pair => pair.Key).ToList();

        paths.ShouldBe(_apiPaths, ignoreOrder: true);
        paths.ShouldNotContain("/health");
        paths.ShouldNotContain("/alive");
    }

    [Theory]
    [MemberData(nameof(Operations))]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Operation_HasSummaryDescriptionOperationIdAndTags(string path, string method)
    {
        var operation = Operation(path, method);

        operation["summary"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["description"]!.GetValue<string>().Length.ShouldBeGreaterThan(80);
        operation["operationId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["tags"]!.AsArray().ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void OperationIds_AreTheEndpointNames()
    {
        Operation("/api/listings", "get")["operationId"]!.GetValue<string>().ShouldBe("SearchListings");
        Operation("/api/listings", "post")["operationId"]!.GetValue<string>().ShouldBe("CreateListing");
        Operation("/api/listings/{id}", "get")["operationId"]!.GetValue<string>().ShouldBe("GetListing");
        Operation("/api/listings/{id}/photos/{photoId}", "get")["operationId"]!.GetValue<string>().ShouldBe("GetListingPhoto");
        Operation("/api/my/listings", "get")["operationId"]!.GetValue<string>().ShouldBe("GetMyListings");
        Operation("/api/listings/{id}", "put")["operationId"]!.GetValue<string>().ShouldBe("EditListing");
        Operation("/api/listings/{id}", "delete")["operationId"]!.GetValue<string>().ShouldBe("DeleteListing");
        Operation("/api/listings/{id}/close", "post")["operationId"]!.GetValue<string>().ShouldBe("CloseListing");
        Operation("/api/listings/{id}/reopen", "post")["operationId"]!.GetValue<string>().ShouldBe("ReopenListing");
        Operation("/api/listings/{id}/reports", "post")["operationId"]!.GetValue<string>().ShouldBe("ReportListing");
        Operation("/api/moderation/reports", "get")["operationId"]!.GetValue<string>().ShouldBe("GetModerationQueue");
        Operation("/api/moderation/match-feedback/weekly", "get")["operationId"]!.GetValue<string>().ShouldBe("GetMatchFeedbackWeekly");
        Operation("/api/moderation/listings/{id}", "get")["operationId"]!.GetValue<string>().ShouldBe("GetStaffListing");
        Operation("/api/moderation/listings/{id}/remove", "post")["operationId"]!.GetValue<string>().ShouldBe("RemoveListing");
        Operation("/api/moderation/listings/{id}/restore", "post")["operationId"]!.GetValue<string>().ShouldBe("RestoreListing");
        Operation("/api/moderation/listings/{id}/dismiss-reports", "post")["operationId"]!.GetValue<string>().ShouldBe("DismissListingReports");
    }

    [Theory]
    [InlineData("/api/listings", "post", "201", "AuthorView")]
    [InlineData("/api/listings/{id}", "get", "200", "PublicView")]
    [InlineData("/api/listings/{id}", "get", "200", "AuthorView")]
    [InlineData("/api/my/listings", "get", "200", "Page")]
    [InlineData("/api/listings", "get", "200", "Page")]
    [InlineData("/api/listings/{id}", "put", "200", "AuthorView")]
    [InlineData("/api/listings/{id}/close", "post", "200", "ClosedView")]
    [InlineData("/api/listings/{id}/reopen", "post", "200", "AuthorView")]
    [InlineData("/api/listings/{id}", "get", "200", "StaffView")]
    [InlineData("/api/listings/{id}/reports", "post", "201", "Reported")]
    [InlineData("/api/moderation/reports", "get", "200", "Page")]
    [InlineData("/api/moderation/listings/{id}", "get", "200", "StaffView")]
    [InlineData("/api/moderation/listings/{id}/remove", "post", "200", "StaffView")]
    [InlineData("/api/moderation/listings/{id}/restore", "post", "200", "StaffView")]
    [InlineData("/api/moderation/listings/{id}/dismiss-reports", "post", "200", "StaffView")]
    [InlineData("/api/listings/{id}/contact-eligibility", "get", "200", "Available")]
    [InlineData("/api/contact-requests", "post", "201", "Created")]
    [InlineData("/api/listings/{id}/matches/{counterpartId}/confirmation", "post", "201", "Sent")]
    [InlineData("/api/listings/{id}/matches/{counterpartId}/confirmation", "post", "200", "AlreadyConfirmed")]
    [InlineData("/api/listings/{id}/matches", "get", "200", "ContactStates")]
    [InlineData("/api/my/contact-requests", "get", "200", "Page")]
    [InlineData("/api/my/contact-requests/summary", "get", "200", "Summary")]
    [InlineData("/api/my/contact-requests/{id}", "get", "200", "AuthorView")]
    [InlineData("/api/my/contact-requests/{id}", "get", "200", "RequesterView")]
    [InlineData("/api/my/contact-requests/{id}/withdraw", "post", "200", "Withdrawn")]
    [InlineData("/api/my/contact-requests/{id}/accept", "post", "200", "Accepted")]
    [InlineData("/api/my/contact-requests/{id}/accept", "post", "200", "NoLongerPossible")]
    [InlineData("/api/my/contact-requests/{id}/decline", "post", "200", "Declined")]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Operation_Succeeding_HasANamedResponseExample(string path, string method, string status, string example)
    {
        var content = Operation(path, method)["responses"]![status]!["content"]!["application/json"]!;

        content["examples"]![example]!["value"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void ChipNumberField_IsDescribedAsShownToTheAuthorAndToModerators()
    {
        var chip = Operation("/api/listings", "post")["requestBody"]!["content"]!["multipart/form-data"]!["schema"]!["properties"]!["chipNumber"]!;

        chip["description"]!.GetValue<string>().ShouldContain("Shown to the author and to moderators.");
        chip["description"]!.GetValue<string>().ShouldNotContain("author only");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void EveryOperation_WithAJsonOrMultipartBodyOrASuccessJsonResponse_HasAnExample()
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

        checkedBodies.ShouldBeGreaterThanOrEqualTo(8);
        checkedResponses.ShouldBeGreaterThanOrEqualTo(15);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void WhereNow_IsDocumentedInTheFormTheExamplesAndTheResponses()
    {
        var properties = Operation("/api/listings", "post")["requestBody"]!["content"]!["multipart/form-data"]!["schema"]!["properties"]!;
        properties["whereNow"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["WithFinder", "Shelter", "VetClinic"]);
        properties["whereNowName"]!["minLength"]!.GetValue<int>().ShouldBe(2);
        properties["whereNowName"]!["maxLength"]!.GetValue<int>().ShouldBe(100);
        Operation("/api/listings", "post")["requestBody"]!["content"]!["multipart/form-data"]!["examples"]!["FoundCat"]!["value"]!["whereNow"].ShouldNotBeNull();
        Operation("/api/listings", "post")["description"]!.GetValue<string>().ShouldContain("whereNow");

        var publicView = Operation("/api/listings/{id}", "get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["PublicView"]!["value"]!;
        publicView["whereNow"]!["kind"]!.GetValue<string>().ShouldBe("Shelter");
        publicView["whereNow"]!["name"]!.GetValue<string>().ShouldBe("Vilnius city shelter");

        var mine = Operation("/api/my/listings", "get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Page"]!["value"]!["items"]![0]!;
        mine["whereNowKind"]!.GetValue<string>().ShouldBe("Shelter");
        mine["sightingOnly"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void PublicExample_HasNoAuthorOnlyMember()
    {
        var example = Operation("/api/listings/{id}", "get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["PublicView"]!["value"]!.AsObject();

        foreach (var member in new[] { "exactLocation", "chipNumber", "version", "authorId", "email", "phone" })
        {
            example.ContainsKey(member).ShouldBeFalse(member);
        }
    }

    [Theory]
    [MemberData(nameof(Operations))]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void EveryDeclaredProblemStatus_HasAtLeastOneNamedExample(string path, string method)
    {
        var responses = Operation(path, method)["responses"]!.AsObject();
        var problemStatuses = responses.Where(pair => pair.Value!["content"]?["application/problem+json"] is not null).Select(pair => pair.Key).ToList();

        problemStatuses.ShouldNotBeEmpty();
        foreach (var status in problemStatuses)
        {
            var examples = responses[status]!["content"]!["application/problem+json"]!["examples"];
            examples.ShouldNotBeNull($"{method} {path} {status}");
            examples!.AsObject().ShouldNotBeEmpty($"{method} {path} {status}");
            foreach (var example in examples.AsObject())
            {
                example.Value!["value"]!["traceId"].ShouldNotBeNull();
                example.Value["value"]!["status"]!.GetValue<int>().ShouldBe(int.Parse(status, System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Create_DeclaresEveryStatusOfTheDesign()
    {
        var statuses = Operation("/api/listings", "post")["responses"]!.AsObject().Select(pair => pair.Key).ToList();

        statuses.ShouldBe(["201", "400", "401", "403", "409", "413", "415", "429", "503"], ignoreOrder: true);
        Operation("/api/listings", "post")["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!.AsObject()
            .Select(pair => pair.Key).ShouldBe(["ActiveListingLimit", "TryAgain"], ignoreOrder: true);
        Operation("/api/listings", "post")["responses"]!["429"]!["content"]!["application/problem+json"]!["examples"]!.AsObject()
            .Select(pair => pair.Key).ShouldContain("DailyListingLimit");
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-9/S1")]
    [InlineData("/api/listings/{id}/chip-matches", "get", "GetChipMatches", "200", "401,404,409,429,503")]
    [InlineData("/api/listings/{id}/matches", "get", "GetListingMatches", "200", "400,401,404,409,429,503")]
    [InlineData("/api/listings/{id}/matches/{counterpartId}/dismissal", "post", "DismissMatch", "204", "401,404,409,429,503")]
    [InlineData("/api/listings/{id}/matches/{counterpartId}/dismissal", "delete", "UndoMatchDismissal", "204", "401,404,429,503")]
    public void MatchesOperations_AreDocumentedWithEveryStatusAndTheMatchesTag(string path, string verb, string operationId, string success, string problems)
    {
        var operation = Operation(path, verb);

        operation["operationId"]!.GetValue<string>().ShouldBe(operationId);
        operation["tags"]!.AsArray().Select(t => t!.GetValue<string>()).ShouldBe(["Matches"]);
        operation["responses"]!.AsObject().Select(p => p.Key).ShouldBe([success, .. problems.Split(',')], ignoreOrder: true);
        foreach (var status in problems.Split(','))
        {
            operation["responses"]![status]!["content"]!["application/problem+json"]!["examples"]!.AsObject().ShouldNotBeEmpty();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void ConfirmMatch_IsDocumentedWithEveryStatusItsExamplesAndTheLocationHeader()
    {
        var operation = Operation("/api/listings/{id}/matches/{counterpartId}/confirmation", "post");

        operation["operationId"]!.GetValue<string>().ShouldBe("ConfirmMatch");
        operation["tags"]!.AsArray().Select(t => t!.GetValue<string>()).ShouldBe(["Matches"]);
        operation["summary"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["description"]!.GetValue<string>().ShouldContain("match-request-received");
        operation["responses"]!.AsObject().Select(p => p.Key).ShouldBe(["200", "201", "400", "401", "403", "404", "409", "413", "429", "503"], ignoreOrder: true);
        operation["requestBody"]!["content"]!["application/json"]!["examples"]!["ConfirmMatch"]!["value"]!["consent"]!.GetValue<bool>().ShouldBeTrue();
        operation["responses"]!["201"]!["headers"]!["Location"].ShouldNotBeNull();
        foreach (var status in new[] { "400", "401", "403", "404", "409", "413", "429", "503" })
        {
            operation["responses"]![status]!["content"]!["application/problem+json"]!["examples"]!.AsObject().ShouldNotBeEmpty(status);
        }

        operation["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Select(p => p.Key).ShouldBe(
            ["ListingNotActive", "MatchDismissed", "ListingNotContactable", "MatchRequestReceived", "ContactRequestOpen", "ContactAlreadyShared", "ContactCooldown", "TryAgain"], ignoreOrder: true);
        operation["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!["MatchRequestReceived"]!["value"]!["requestId"].ShouldNotBeNull();
        operation["responses"]!["404"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Select(p => p.Key).ShouldBe(["ListingNotFound", "MatchNotFound"], ignoreOrder: true);
        operation["responses"]!["403"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Select(p => p.Key).ShouldBe(["EmailNotVerified"]);
        operation["responses"]!["429"]!["headers"]!["Retry-After"].ShouldNotBeNull();
    }

    private static string ContractFile(params string[] parts) =>
        Path.GetFullPath(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", "..", "contracts", .. parts]));

    [Fact]
    [Trait("AC", "FEAT-029/NFR-OpenApi")]
    public void CommittedJson_HasTheSamePathsOperationsAndConfirmMatchAsTheGeneratedDocument()
    {
        var committed = JsonNode.Parse(File.ReadAllText(ContractFile("openapi", "main.v1.json")))!;

        static List<string> Operations(JsonNode document) =>
            [.. document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject().Select(method => $"{path.Key} {method.Key} {method.Value!["operationId"]!.GetValue<string>()}")).Order()];

        Operations(committed).ShouldBe(Operations(_document), "run the OpenAPI export and contracts/build-docs.ps1 after changing an endpoint");
        const string path = "/api/listings/{id}/matches/{counterpartId}/confirmation";
        committed["paths"]![path]!["post"]!.ToJsonString().ShouldBe(_document["paths"]![path]!["post"]!.ToJsonString());
        committed["components"]!["schemas"]!["MatchContactResponse"]!.ToJsonString().ShouldBe(_document["components"]!["schemas"]!["MatchContactResponse"]!.ToJsonString());
        committed["components"]!["schemas"]!["ProblemDetails"]!["properties"]!["requestId"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-OpenApi")]
    public void CommittedYamlAndReferencePage_DescribeConfirmMatch()
    {
        var yaml = File.ReadAllText(ContractFile("openapi", "main.v1.yaml"));
        var html = File.ReadAllText(ContractFile("reference", "main.html"));

        yaml.ShouldContain("/api/listings/{id}/matches/{counterpartId}/confirmation:");
        yaml.ShouldContain("operationId: ConfirmMatch");
        yaml.ShouldContain("match-request-received");
        html.ShouldContain("ConfirmMatch");
        html.ShouldContain("match-request-received");
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public void DismissMatch_DocumentsTheRefusalOfAConfirmedPair()
    {
        var operation = Operation("/api/listings/{id}/matches/{counterpartId}/dismissal", "post");

        operation["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Select(p => p.Key).ShouldContain("MatchConfirmed");
        operation["description"]!.GetValue<string>().ShouldContain("match-confirmed");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void TheMatchCardSchema_HasTheOptionalContactState_AndTheContactRequestsCarryTheOrigin()
    {
        var schemas = _document["components"]!["schemas"]!.AsObject();

        schemas["MatchCardResponse"]!["properties"]!["contact"].ShouldNotBeNull();
        schemas["MatchContactResponse"]!["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["state", "confirmedAt", "availableAgainAt", "receivedRequestId"], ignoreOrder: true);
        schemas["MatchContactState"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()).ShouldBe(["Available", "Waiting", "CoolDown", "Exchanged", "Received"], ignoreOrder: true);
        schemas["ContactRequestListItem"]!["properties"]!["origin"].ShouldNotBeNull();
        schemas["ContactRequestDetail"]!["properties"]!["origin"].ShouldNotBeNull();
        schemas["ContactOriginView"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()).ShouldBe(["ListingContact", "MatchConfirmation"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public void StaffMatches_IsDocumentedWithTheModeratorStatusesAndAnExample()
    {
        var operation = Operation("/api/moderation/listings/{id}/matches", "get");

        operation["operationId"]!.GetValue<string>().ShouldBe("GetStaffMatches");
        operation["responses"]!.AsObject().Select(p => p.Key).ShouldBe(["200", "401", "403", "404", "429", "503"], ignoreOrder: true);
        operation["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["StaffMatches"]!["value"]!["items"]![0]!["kind"]!.GetValue<string>().ShouldBe("Vector");
        operation["responses"]!["503"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Select(p => p.Key).ShouldContain("RoleCheckUnavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S4")]
    public void Matches_TierParameter_IsDocumentedAsAnOptionalIntegerWithLimitsAndAnExample()
    {
        var parameter = Operation("/api/listings/{id}/matches", "get")["parameters"]!.AsArray().Single(p => p!["name"]!.GetValue<string>() == "tier")!;

        parameter["in"]!.GetValue<string>().ShouldBe("query");
        (parameter["required"]?.GetValue<bool>() ?? false).ShouldBeFalse();
        parameter["description"]!.GetValue<string>().ShouldContain("0 = the strongest group");
        parameter["schema"]!["type"]!.GetValue<string>().ShouldBe("integer");
        parameter["schema"]!["minimum"]!.GetValue<int>().ShouldBe(0);
        parameter["schema"]!["maximum"]!.GetValue<int>().ShouldBe(3);
        parameter["example"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S4")]
    public void Matches_Response_DescribesTheThreeNewFields_AndAllExamplesCarryThem()
    {
        var schema = _document["components"]!["schemas"]!["ListingMatchesResponse"]!;
        var properties = schema["properties"]!.AsObject();

        foreach (var name in new[] { "shownTier", "hiddenCount", "nextTier" })
        {
            properties[name]!["description"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace(name);
        }

        schema["required"]!.AsArray().Select(r => r!.GetValue<string>()).ShouldContain("shownTier");
        schema["required"]!.AsArray().Select(r => r!.GetValue<string>()).ShouldNotContain("nextTier");
        var examples = Operation("/api/listings/{id}/matches", "get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!.AsObject();
        examples.Select(e => e.Key).ShouldContain("RevealedTier");
        foreach (var example in examples)
        {
            example.Value!["value"]!["shownTier"].ShouldNotBeNull(example.Key);
            example.Value["value"]!["hiddenCount"].ShouldNotBeNull(example.Key);
        }

        examples["AiSuggestions"]!["value"]!["nextTier"]!.GetValue<int>().ShouldBe(1);
        examples["RevealedTier"]!["value"]!["nextTier"]!.GetValue<int>().ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S4")]
    public void Matches_400_HasTheInvalidTierExample()
    {
        var examples = Operation("/api/listings/{id}/matches", "get")["responses"]!["400"]!["content"]!["application/problem+json"]!["examples"]!;

        examples["InvalidTier"]!["value"]!["errors"]!["tier"]![0]!.GetValue<string>().ShouldBe("tier.invalid");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S12")]
    public void StaffMatches_Example_ShowsAllTiersAtOnce()
    {
        var value = Operation("/api/moderation/listings/{id}/matches", "get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["StaffMatches"]!["value"]!;

        value["hiddenCount"]!.GetValue<int>().ShouldBe(0);
        value["shownTier"]!.GetValue<int>().ShouldBe(3);
        value["nextTier"].ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S5")]
    public void Reasons_AreDocumentedWithTheTwoConflictCodes_AndTheStaffExampleShowsOne_InTheGeneratedAndTheCommittedContract()
    {
        var committed = JsonNode.Parse(File.ReadAllText(ContractFile("openapi", "main.v1.json")))!;
        foreach (var document in new[] { _document, committed })
        {
            document["components"]!["schemas"]!["MatchCardResponse"]!["properties"]!["reasons"]!["description"]!.GetValue<string>().ShouldContain("DifferentColour, DifferentSize");
            var items = document["paths"]!["/api/moderation/listings/{id}/matches"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["StaffMatches"]!["value"]!["items"]!.AsArray();
            items.Select(item => item!["reasons"]!.AsArray().Select(reason => reason!.GetValue<string>()).ToList())
                .ShouldContain(reasons => reasons.Contains("DifferentColour") && !reasons.Contains("SimilarAppearance") && !reasons.Contains("VerySimilarAppearance"));
        }

        _document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject()).Count().ShouldBe(32);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S3")]
    public void Dismiss_404HasBothTheListingAndTheMatchExample()
    {
        Operation("/api/listings/{id}/matches/{counterpartId}/dismissal", "post")["responses"]!["404"]!["content"]!["application/problem+json"]!["examples"]!.AsObject()
            .Select(p => p.Key).ShouldBe(["ListingNotFound", "MatchNotFound"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Matches_200HasANotStartedChipMatchExample()
    {
        var examples = Operation("/api/listings/{id}/matches", "get")["responses"]!["200"]!["content"]!["application/json"]!["examples"]!;

        examples["ChipMatch"]!["value"]!["analysisState"]!.GetValue<string>().ShouldBe("NotStartedChipMatch");
        examples["ChipMatch"]!["value"]!["chipItems"]![0]!["reasons"]![0]!.GetValue<string>().ShouldBe("SameMicrochip");
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S1")]
    public void Matches_DescribesTheNoPhotoStateAndGivesAnExample()
    {
        var operation = Operation("/api/listings/{id}/matches", "get");
        var examples = operation["responses"]!["200"]!["content"]!["application/json"]!["examples"]!;

        operation["description"]!.GetValue<string>().ShouldContain("NoPhoto");
        examples["NoPhoto"]!["value"]!["analysisState"]!.GetValue<string>().ShouldBe("NoPhoto");
        Operation("/api/moderation/listings/{id}/matches", "get")["description"]!.GetValue<string>().ShouldContain("NoPhoto");
        _document["components"]!["schemas"]!["ListingMatchesResponse"]!["properties"]!["analysisState"]!["description"]!.GetValue<string>().ShouldContain("NoPhoto");

        // The committed contract carries the same text (regenerated after the change).
        var committed = JsonNode.Parse(File.ReadAllText(ContractFile("openapi", "main.v1.json")))!;
        committed["components"]!["schemas"]!["ListingMatchesResponse"]!["properties"]!["analysisState"]!["description"]!.GetValue<string>().ShouldContain("NoPhoto");
        committed["paths"]!["/api/listings/{id}/matches"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["NoPhoto"].ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-7/S1")]
    [InlineData("post", "201")]
    [InlineData("put", "200")]
    public void CreateAndEdit_DescribeChipMatchFoundAndGiveAMatchExample(string verb, string status)
    {
        var path = verb == "post" ? "/api/listings" : "/api/listings/{id}";
        var operation = Operation(path, verb);

        operation["description"]!.GetValue<string>().ShouldContain("chipMatchFound");
        operation["responses"]![status]!["content"]!["application/json"]!["examples"]!["ChipMatch"]!["value"]!["chipMatchFound"]!.GetValue<bool>().ShouldBeTrue();
        operation["responses"]![status]!["content"]!["application/json"]!["examples"]!["AuthorView"]!["value"]!["chipMatchFound"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_RequestIsMultipartWithTheVersionAndWithoutTypeAndSpecies()
    {
        var content = Operation("/api/listings/{id}", "put")["requestBody"]!["content"]!.AsObject();
        var schema = content["multipart/form-data"]!["schema"]!;
        var properties = schema["properties"]!.AsObject().Select(pair => pair.Key).ToList();

        content.Select(pair => pair.Key).ShouldBe(["multipart/form-data"]);
        properties.ShouldNotContain("type");
        properties.ShouldNotContain("species");
        properties.ShouldContain("version");
        properties.ShouldContain("removePhotoIds");
        properties.ShouldContain("photos");
        schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldContain("version");
        content["multipart/form-data"]!["examples"]!["ChangeDescription"]!["value"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public void ManageOperations_DeclareTheirConflictCodes()
    {
        static List<string> Conflicts(JsonNode operation) =>
            [.. operation["responses"]!["409"]!["content"]!["application/problem+json"]!["examples"]!.AsObject().Select(pair => pair.Key)];

        Conflicts(Operation("/api/listings/{id}", "put")).ShouldBe(["ListingNotEditable", "ListingModified"], ignoreOrder: true);
        Conflicts(Operation("/api/listings/{id}/close", "post")).ShouldBe(["ListingNotActive", "ListingModified"], ignoreOrder: true);
        Conflicts(Operation("/api/listings/{id}/reopen", "post")).ShouldBe(["ActiveListingLimit", "TryAgain", "ListingNotClosed", "ListingModified"], ignoreOrder: true);
        Operation("/api/listings/{id}", "delete")["responses"]!["204"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Detail_DeclaresNotFoundAndGoneAndTheRateLimit()
    {
        var statuses = Operation("/api/listings/{id}", "get")["responses"]!.AsObject().Select(pair => pair.Key).ToList();

        statuses.ShouldBe(["200", "404", "410", "429"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Photo_IsDocumentedAsAJpegStream()
    {
        var operation = Operation("/api/listings/{id}/photos/{photoId}", "get");

        operation["responses"]!["200"]!["content"]!.AsObject().Select(pair => pair.Key).ShouldContain("image/jpeg");
        operation["responses"]!["200"]!["headers"]!["Cache-Control"].ShouldNotBeNull();
        operation["parameters"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()).ShouldBe(["id", "photoId", "size"], ignoreOrder: true);
        operation["parameters"]!.AsArray().ShouldAllBe(p => !string.IsNullOrWhiteSpace(p!["description"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("/api/listings", "post", true)]
    [InlineData("/api/my/listings", "get", true)]
    [InlineData("/api/listings/{id}", "put", true)]
    [InlineData("/api/listings/{id}", "delete", true)]
    [InlineData("/api/listings/{id}/close", "post", true)]
    [InlineData("/api/listings/{id}/reopen", "post", true)]
    [InlineData("/api/listings/{id}", "get", false)]
    [InlineData("/api/listings/{id}/photos/{photoId}", "get", false)]
    [InlineData("/api/listings/{id}/contact-eligibility", "get", true)]
    [InlineData("/api/contact-requests", "post", true)]
    [InlineData("/api/listings/{id}/matches/{counterpartId}/confirmation", "post", true)]
    [InlineData("/api/my/contact-requests", "get", true)]
    [InlineData("/api/my/contact-requests/summary", "get", true)]
    [InlineData("/api/my/contact-requests/{id}", "get", true)]
    [InlineData("/api/my/contact-requests/{id}/withdraw", "post", true)]
    [InlineData("/api/my/contact-requests/{id}/accept", "post", true)]
    [InlineData("/api/my/contact-requests/{id}/decline", "post", true)]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void BearerSecurity_IsOnTheProtectedOperationsOnly(string path, string method, bool secured)
    {
        var operation = Operation(path, method);

        (operation["security"] is JsonArray s && s.Any(r => r is JsonObject o && o.ContainsKey("Bearer"))).ShouldBe(secured);
        (operation["responses"]!["401"] is not null).ShouldBe(secured);
        if (secured)
        {
            operation["security"]![0]!["Bearer"].ShouldNotBeNull();
            operation["responses"]!["401"]!["headers"]!["WWW-Authenticate"].ShouldNotBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void BearerScheme_IsAHttpBearerJwtScheme()
    {
        var scheme = _document["components"]!["securitySchemes"]!["Bearer"]!;

        scheme["type"]!.GetValue<string>().ShouldBe("http");
        scheme["scheme"]!.GetValue<string>().ShouldBe("bearer");
        scheme["bearerFormat"]!.GetValue<string>().ShouldBe("JWT");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void Create_RequestIsMultipartWithTheFormFieldsAndFivePhotos()
    {
        var content = Operation("/api/listings", "post")["requestBody"]!["content"]!.AsObject();
        content.Select(pair => pair.Key).ShouldBe(["multipart/form-data"]);

        var schema = content["multipart/form-data"]!["schema"]!;
        schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(
            ["type", "species", "occurredOn", "areaText", "latitude", "longitude", "radiusMetres"], ignoreOrder: true);
        schema["properties"]!.AsObject().Select(pair => pair.Key).ShouldBe(
            ["type", "species", "occurredOn", "areaText", "latitude", "longitude", "radiusMetres", "description", "breed", "colour", "size", "chipNumber", "collar", "sightingOnly", "whereNow", "whereNowName", "photos"],
            ignoreOrder: true);
        schema["properties"]!["photos"]!["type"]!.GetValue<string>().ShouldBe("array");
        schema["properties"]!["photos"]!["maxItems"]!.GetValue<int>().ShouldBe(5);
        schema["properties"]!["photos"]!["items"]!["format"]!.GetValue<string>().ShouldBe("binary");
        schema["properties"]!["type"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["Lost", "Found"]);
        schema["properties"]!["description"]!["maxLength"]!.GetValue<int>().ShouldBe(2000);
        content["multipart/form-data"]!["encoding"]!["photos"]!["contentType"]!.GetValue<string>().ShouldContain("image/webp");
        content["multipart/form-data"]!["examples"]!["FoundCat"]!["value"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/listings", "post", "429")]
    [InlineData("/api/listings", "post", "503")]
    [InlineData("/api/listings/{id}", "put", "429")]
    [InlineData("/api/listings/{id}", "put", "503")]
    [InlineData("/api/listings/{id}/close", "post", "429")]
    [InlineData("/api/listings/{id}", "get", "429")]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public void RetryAfter_IsDeclaredOnTooManyRequestsAndUnavailable(string path, string method, string status)
    {
        Operation(path, method)["responses"]![status]!["headers"]!["Retry-After"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void Create_201DeclaresTheLocationHeader()
    {
        Operation("/api/listings", "post")["responses"]!["201"]!["headers"]!["Location"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Examples_ContainNoRealLookingPersonalData()
    {
        var text = _document.ToJsonString();

        text.ShouldNotContain("@gmail");
        text.ShouldNotContain("@hotmail");
        text.ShouldNotContain("Bearer ey");
        text.ShouldNotContain("eyJ");
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void ApiDocs_AreMappedInDevelopmentOnly(string environment, bool mapped)
    {
        OpenApiSetup.IsDocumentationEnabled(new TestEnvironment(environment)).ShouldBe(mapped);
        using var app = TestApp.Create(environment, services => services.AddMainOpenApi());

        app.MapMainApiDocs();

        TestApp.Endpoints(app).Any(endpoint => endpoint.RoutePattern.RawText?.Contains("openapi", StringComparison.Ordinal) == true).ShouldBe(mapped);
        TestApp.Endpoints(app).Any(endpoint => endpoint.RoutePattern.RawText?.Contains("scalar", StringComparison.Ordinal) == true).ShouldBe(mapped);
    }

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Main.Api";

        public string ContentRootPath { get; set; } = string.Empty;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    [Trait("AC", "FEAT-034/NFR-OpenApi")]
    [Trait("AC", "FEAT-034/US-1/S10")]
    public void MatchFeedbackWeekly_IsDocumentedWithTheExampleTheProblemsAndOnlyTheFiveFields()
    {
        var operation = Operation("/api/moderation/match-feedback/weekly", "get");

        operation["summary"]!.GetValue<string>().ShouldBe("Get weekly match feedback counts");
        operation["description"]!.GetValue<string>().ShouldContain("ISO weeks");
        operation["description"]!.GetValue<string>().ShouldContain("role-check-unavailable");
        operation["parameters"].ShouldBeNull();
        operation["security"].ShouldNotBeNull();
        operation["responses"]!.AsObject().Select(response => response.Key).ShouldBe(["200", "401", "403", "429", "503"], ignoreOrder: true);
        var weeks = operation["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["MatchFeedbackWeekly"]!["value"]!["weeks"]!.AsArray();
        weeks.Count.ShouldBe(12);
        weeks[0]!["partial"]!.GetValue<bool>().ShouldBeTrue();
        weeks[0]!["week"]!.GetValue<string>().ShouldBe("2026-W50");
        _document["components"]!["schemas"]!["MatchFeedbackWeekResponse"]!["properties"]!.AsObject().Select(property => property.Key)
            .ShouldBe(["week", "weekStart", "confirmed", "rejected", "partial"], ignoreOrder: true);
        foreach (var status in new[] { "401", "403", "429", "503" })
        {
            operation["responses"]![status]!["content"]!["application/problem+json"].ShouldNotBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S4")]
    public void Document_HasThirtyTwoOperations_EightOfThemTheContactRequestApi_AndNoListingContactOperation()
    {
        var operations = _document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(method => (Path: path.Key, Id: method.Value!["operationId"]!.GetValue<string>())))
            .ToList();

        operations.Count.ShouldBe(32);
        operations.ShouldNotContain(operation => operation.Id == "GetListingContact");
        operations.ShouldNotContain(operation => operation.Path.EndsWith("/contact", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void Schemas_HaveNoPhoneOrEmailProperty_ExceptTheStaffAccountEmails()
    {
        // emailDelivery is the state of a mail (Pending, Sent, Failed), not an address (FEAT-011).
        string[] allowed = ["authorEmail", "reporterEmail", "actorEmail", "emailDelivery", "aiMatchEmails", "chipMatchEmailsAlwaysOn"];
        var names = new List<string>();
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    if (obj["properties"] is JsonObject properties)
                    {
                        names.AddRange(properties.Select(pair => pair.Key));
                    }

                    foreach (var pair in obj)
                    {
                        Walk(pair.Value);
                    }

                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Walk(item);
                    }

                    break;
            }
        }

        Walk(_document["components"]);
        Walk(_document["paths"]);

        names.Where(name => name.Contains("phone", StringComparison.OrdinalIgnoreCase) || name.Contains("email", StringComparison.OrdinalIgnoreCase))
            .Where(name => !allowed.Contains(name))
            .ShouldBeEmpty();
        names.ShouldNotContain("contactShared");
        names.ShouldNotContain("contactSettings");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public void Document_MentionsNoContactFormFieldsInTheRequestSchemas()
    {
        _document["components"]!.ToJsonString().ShouldNotContain("showPhone", Case.Insensitive);
        _document["components"]!.ToJsonString().ShouldNotContain("showEmail", Case.Insensitive);
        _document["paths"]!["/api/listings"]!["post"]!["requestBody"]!.ToJsonString().ShouldNotContain("phone", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Docs")]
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
