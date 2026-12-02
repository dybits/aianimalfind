using System.Security.Claims;
using System.Text.Json.Nodes;
using Main.Api.Hosting;
using Main.Application.Observability;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.OpenApi;

namespace Main.UnitTests.Features;

/// <summary>
/// Publishing a listing needs a verified e-mail address (FEAT-028, US-6, BR-9): the refusal filter in front of <c>POST /api/listings</c> (decided from the token
/// alone, before the body is read, no staff bypass), the log and the metric, the endpoint wiring and the OpenAPI document.
/// </summary>
public sealed class CreateListingVerifiedEmailTests : IAsyncLifetime
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly ContactFixture _fixture = new();
    private readonly FakeLoggerProvider _loggers = new();
    private WebApplication _app = null!;
    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
        var mappedDataSources = new List<EndpointDataSource>();
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mappedDataSources));
        });
        _app.MapMainEndpoints();
        _app.MapMainHealthChecks();
        mappedDataSources.AddRange(((IEndpointRouteBuilder)_app).DataSources);

        var provider = _app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        _document = JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, TestContext.Current.CancellationToken))!;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _fixture.Dispose();
        _loggers.Dispose();
    }

    private static ClaimsPrincipal Principal(IEnumerable<Claim> extra, string role = "User")
    {
        var claims = new List<Claim> { new("sub", _user.ToString("D")), new("email", "user@example.test"), new("role", role) };
        claims.AddRange(extra);
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private async Task<(object? Result, int NextCalls)> RunFilterAsync(ClaimsPrincipal principal)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_fixture.Metrics);
        services.AddSingleton<ILoggerFactory>(new LoggerFactory([_loggers]));
        var context = new DefaultHttpContext { User = principal, RequestServices = services.BuildServiceProvider() };
        var filter = new RequireVerifiedEmailFilter(RequireVerifiedEmailFilter.ListingCreateAction);
        var next = 0;

        var result = await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(context),
            _ =>
            {
                next++;
                return ValueTask.FromResult<object?>(TypedResults.Created());
            });

        return (result, next);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S1")]
    public async Task Verified_ReachesTheHandler()
    {
        var (result, next) = await RunFilterAsync(Principal([new Claim("email_verified", "true", ClaimValueTypes.Boolean)]));

        next.ShouldBe(1);
        result.ShouldBeOfType<Created>();
    }

    [Theory]
    [Trait("AC", "FEAT-028/US-6/S2")]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("True")]
    [InlineData("1")]
    public async Task ClaimNotExactlyTrue_Is403_AndTheHandlerIsNeverReached(string value)
    {
        var (result, next) = await RunFilterAsync(Principal([new Claim("email_verified", value)]));

        next.ShouldBe(0, "the body is never read, no quota or listing lookup happens, nothing is stored");
        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(403);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/email-not-verified");
        problem.ProblemDetails.Title.ShouldBe("Verify your e-mail first");
        problem.ProblemDetails.Detail.ShouldBe("Verify your e-mail address to publish a listing.");
        problem.ProblemDetails.Extensions.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public async Task MissingClaim_IsRefused_LikeNotVerified()
    {
        var (result, next) = await RunFilterAsync(Principal([]));

        next.ShouldBe(0);
        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public async Task DuplicatedClaim_IsRefused_FailClosed()
    {
        var (result, next) = await RunFilterAsync(Principal([new Claim("email_verified", "true"), new Claim("email_verified", "true")]));

        next.ShouldBe(0);
        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
    }

    [Theory]
    [Trait("AC", "FEAT-028/US-6/S5")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task UnverifiedModeratorAndAdmin_HaveNoBypass(string role)
    {
        var (result, next) = await RunFilterAsync(Principal([new Claim("email_verified", "false")], role));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        next.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S5")]
    public async Task Anonymous_IsLeftToTheEndpoint_Which_Answers401()
    {
        var (_, next) = await RunFilterAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        next.ShouldBe(1, "the 401 comes from the authorization middleware and the endpoint, never a 403");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public async Task Refusal_LogsEventId8838WithTheUserIdOnly_AndCountsOnce()
    {
        using var counter = new MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.listings.refused_unverified");

        await RunFilterAsync(Principal([]));

        var record = _loggers.Collector.GetSnapshot().Single(entry => entry.Id.Id == 8838);
        record.Message.ShouldBe($"Listing create by {_user} refused: the e-mail address is not verified.");
        record.Message.ShouldNotContain("example.test");
        counter.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public async Task Refusal_DoesNotTouchTheContactLogOrMetric()
    {
        using var contact = new MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.contact.refused_unverified");

        await RunFilterAsync(Principal([]));

        contact.GetMeasurementSnapshot().ShouldBeEmpty();
        _loggers.Collector.GetSnapshot().ShouldNotContain(entry => entry.Id.Id == 8824);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Privacy")]
    public void LogMethod_TakesOnlyTheUserId()
    {
        var method = typeof(MainLog).GetMethod(nameof(MainLog.ListingCreateRefusedEmailNotVerified))!;

        method.GetParameters().Select(parameter => parameter.Name).ShouldBe(["logger", "userId"]);
    }

    // ---- endpoint wiring ----------------------------------------------------------------------------------------------------------

    private RouteEndpoint Find(string route, string method) =>
        TestApp.Endpoints(_app).Single(endpoint =>
            endpoint.RoutePattern.RawText!.TrimEnd('/') == route && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(method));

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S1")]
    public void CreateListing_CarriesTheVerifiedEmailRequirement_BeforeTheEmailSync()
    {
        var endpoint = Find("/api/listings", "POST");

        endpoint.Metadata.GetMetadata<RequiresVerifiedEmailMetadata>().ShouldNotBeNull().Action.ShouldBe("listing-create");
        var metadata = endpoint.Metadata.ToList();
        metadata.FindIndex(m => m is RequiresVerifiedEmailMetadata).ShouldBeLessThan(metadata.FindIndex(m => m is SyncEmailVerifiedMetadata));
        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-028/US-6/S4")]
    [InlineData("/api/listings/{id:guid}", "PUT")]
    [InlineData("/api/listings/{id:guid}/close", "POST")]
    [InlineData("/api/listings/{id:guid}/reopen", "POST")]
    [InlineData("/api/listings/{id:guid}", "DELETE")]
    public void EditCloseReopenAndDelete_DoNotRequireAVerifiedEmail(string route, string method)
    {
        Find(route, method).Metadata.GetMetadata<RequiresVerifiedEmailMetadata>().ShouldBeNull();
    }

    // ---- OpenAPI ----------------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-028/NFR-OpenApi")]
    public void OpenApi_CreateListing_Documents403WithAnExampleAndTheRule()
    {
        var operation = _document["paths"]!["/api/listings"]!["post"]!;

        var examples = operation["responses"]!["403"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();
        examples["EmailNotVerified"]!["value"]!["type"]!.GetValue<string>().ShouldEndWith("/email-not-verified");
        examples["EmailNotVerified"]!["value"]!["status"]!.GetValue<int>().ShouldBe(403);
        examples["EmailNotVerified"]!["value"]!["detail"]!.GetValue<string>().ShouldBe("Verify your e-mail address to publish a listing.");
        operation["description"]!.GetValue<string>().ShouldContain("email-not-verified");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-OpenApi")]
    public void OpenApi_DeleteListing_DescribesTheRealDeletion_AndTheRepeatDelete404Example()
    {
        var operation = _document["paths"]!["/api/listings/{id}"]!["delete"]!;

        var description = operation["description"]!.GetValue<string>();
        description.ShouldContain("within 24 hours", Case.Insensitive);
        description.ShouldContain("no undo");
        description.ShouldContain("already deleted");
        description.ShouldNotContain("hidden everywhere");
        var example = operation["responses"]!["404"]!["content"]!["application/problem+json"]!["examples"]!["NotFound"]!;
        example["summary"]!.GetValue<string>().ShouldContain("already deleted");
        example["value"]!["status"]!.GetValue<int>().ShouldBe(404);
    }

    [Theory]
    [Trait("AC", "FEAT-028/NFR-OpenApi")]
    [InlineData("/api/listings", "post")]
    [InlineData("/api/listings/{id}", "delete")]
    public void CommittedContract_MatchesTheGeneratedDescription_ForTheChangedOperations(string path, string method)
    {
        var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "contracts", "openapi", "main.v1.json"));
        var committed = JsonNode.Parse(File.ReadAllText(file))!;

        committed["paths"]![path]![method]!["description"]!.GetValue<string>()
            .ShouldBe(_document["paths"]![path]![method]!["description"]!.GetValue<string>(), "run contracts/update-openapi.ps1 after changing the endpoint text");
        committed["paths"]![path]![method]!["responses"]!.AsObject().Select(pair => pair.Key)
            .ShouldBe(_document["paths"]![path]![method]!["responses"]!.AsObject().Select(pair => pair.Key), ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-OpenApi")]
    public void OpenApi_TheRetentionBlock_IsDocumentedOnTheDetailsAndOnMyListings_AndInTheCommittedContract()
    {
        var committed = JsonNode.Parse(File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "contracts", "openapi", "main.v1.json"))))!;

        foreach (var document in new[] { _document, committed })
        {
            var schemas = document["components"]!["schemas"]!;
            schemas["ListingDetailsResponse"]!["properties"]!["retention"].ShouldNotBeNull();
            schemas["MyListingSummaryResponse"]!["properties"]!["retention"].ShouldNotBeNull();
            var block = schemas["RetentionResponse"]!;
            block["required"]!.AsArray().Select(node => node!.GetValue<string>()).ShouldBe(["deleteOn", "noticeSent"], ignoreOrder: true);
            block["properties"]!["deleteOn"]!["format"]!.GetValue<string>().ShouldBe("date");
            block["description"]!.GetValue<string>().ShouldContain("Author only");
        }
    }
}
