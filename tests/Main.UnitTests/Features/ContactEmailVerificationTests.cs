using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.ContactRequests;
using Main.Api.Hosting;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Queries;
using Main.Application.Observability;
using Main.UnitTests.ContactRequests;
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
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>
/// Contact requests need a verified e-mail address (FEAT-013 T11, ADR-0025): the claim parsing (fail closed), the refusal filter in front of create
/// and accept, the untouched decline and withdraw, the eligibility state, the problem shape, the metric and the OpenAPI document.
/// </summary>
public sealed class ContactEmailVerificationTests : IAsyncLifetime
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Principal(IEnumerable<Claim> extra, string role = "User")
    {
        var claims = new List<Claim> { new("sub", _user.ToString("D")), new("email", "user@example.test"), new("role", role) };
        claims.AddRange(extra);
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    // ---- claim parsing: fail closed -----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S7")]
    public void Claim_TrueOnce_IsVerified()
    {
        CurrentUser.TryGet(Principal([new Claim("email_verified", "true", ClaimValueTypes.Boolean)]), requireEmail: false, out var user).ShouldBeTrue();

        user!.EmailVerified.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S7")]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("True ")]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData(" true")]
    public void Claim_AnyOtherValue_IsNotVerified(string value)
    {
        CurrentUser.TryGet(Principal([new Claim("email_verified", value)]), requireEmail: false, out var user).ShouldBeTrue();

        user!.EmailVerified.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S7")]
    public void Claim_Missing_IsNotVerified()
    {
        CurrentUser.TryGet(Principal([]), requireEmail: false, out var user).ShouldBeTrue();

        user!.EmailVerified.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S7")]
    [InlineData("true", "false")]
    [InlineData("false", "true")]
    [InlineData("true", "true")]
    public void Claim_Duplicated_IsNotVerified(string first, string second)
    {
        CurrentUser.TryGet(Principal([new Claim("email_verified", first), new Claim("email_verified", second)]), requireEmail: false, out var user).ShouldBeTrue();

        user!.EmailVerified.ShouldBeFalse();
    }

    // ---- the refusal filter -----------------------------------------------------------------------------------------------

    private async Task<(object? Result, int NextCalls)> RunFilterAsync(ClaimsPrincipal principal, string action)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_fixture.Metrics);
        services.AddSingleton<ILoggerFactory>(new LoggerFactory([_loggers]));
        var context = new DefaultHttpContext { User = principal, RequestServices = services.BuildServiceProvider() };
        var filter = new RequireVerifiedEmailFilter(action);
        var next = 0;

        var result = await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(context),
            _ =>
            {
                next++;
                return ValueTask.FromResult<object?>(TypedResults.Ok());
            });

        return (result, next);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S2")]
    [InlineData("create")]
    [InlineData("accept")]
    [InlineData("match-confirm")]
    public async Task Unverified_IsRefusedWith403_BeforeTheHandler_AndCountedWithTheActionOnly(string action)
    {
        using var counter = new MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.contact.refused_unverified");

        var (result, next) = await RunFilterAsync(Principal([new Claim("email_verified", "false")]), action);

        next.ShouldBe(0, "the handler is never reached");
        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(403);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/email-not-verified");
        problem.ProblemDetails.Title.ShouldBe("Verify your e-mail first");
        var measurement = counter.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Tags.Keys.ShouldBe(["action"]);
        measurement.Tags["action"].ShouldBe(action);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public async Task Refusal_LogsOnlyTheUserIdAndTheAction_NotTheAddress()
    {
        await RunFilterAsync(Principal([]), "accept");

        var record = _loggers.Collector.GetSnapshot().Single(entry => entry.Id.Id == 8824);
        record.Message.ShouldBe($"Contact accept by {_user} refused: the e-mail address is not verified.");
        record.Message.ShouldNotContain("example.test");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S2")]
    [InlineData("User")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task Unverified_ModeratorAndAdmin_HaveNoBypass(string role)
    {
        var (result, next) = await RunFilterAsync(Principal([], role), "create");

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
        next.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S6")]
    public async Task Verified_ReachesTheHandler_Unchanged()
    {
        var (result, next) = await RunFilterAsync(Principal([new Claim("email_verified", "true")]), "create");

        next.ShouldBe(1);
        result.ShouldBeOfType<Ok>();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S7")]
    public async Task Anonymous_IsLeftToTheEndpoint_Which_Answers401NotTheFilter()
    {
        var (_, next) = await RunFilterAsync(new ClaimsPrincipal(new ClaimsIdentity()), "accept");

        next.ShouldBe(1, "the 401 comes from the endpoint, never a 403 for an anonymous caller");
    }

    // ---- endpoint wiring ----------------------------------------------------------------------------------------------------------

    private RouteEndpoint Find(string route, string method) =>
        TestApp.Endpoints(_app).Single(endpoint =>
            endpoint.RoutePattern.RawText!.TrimEnd('/') == route && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(method));

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S2")]
    [InlineData("/api/contact-requests", "create")]
    [InlineData("/api/my/contact-requests/{id:guid}/accept", "accept")]
    [InlineData("/api/listings/{id:guid}/matches/{counterpartId:guid}/confirmation", "match-confirm")]
    public void CreateAndAccept_CarryTheVerifiedEmailRequirement(string route, string action)
    {
        Find(route, "POST").Metadata.GetMetadata<RequiresVerifiedEmailMetadata>().ShouldNotBeNull().Action.ShouldBe(action);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S4")]
    [InlineData("/api/my/contact-requests/{id:guid}/decline", "POST")]
    [InlineData("/api/my/contact-requests/{id:guid}/withdraw", "POST")]
    [InlineData("/api/my/contact-requests", "GET")]
    [InlineData("/api/my/contact-requests/summary", "GET")]
    [InlineData("/api/my/contact-requests/{id:guid}", "GET")]
    [InlineData("/api/listings/{id:guid}/contact-eligibility", "GET")]
    public void EverythingElse_DoesNotRequireAVerifiedEmail(string route, string method)
    {
        Find(route, method).Metadata.GetMetadata<RequiresVerifiedEmailMetadata>().ShouldBeNull();
    }

    // ---- eligibility ------------------------------------------------------------------------------------------------------------------

    private readonly Mock<IContactRequestQueries> _queries = new();

    private GetContactEligibilityHandler Eligibility() =>
        new(_queries.Object, _fixture.Time, Options.Create(_fixture.Options), new FakeLogger<GetContactEligibilityHandler>());

    private void Ready()
    {
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _queries.Setup(q => q.GetListingFactsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author)]);
        _queries.Setup(q => q.GetPairEntriesAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _queries.Setup(q => q.GetUsageAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RequestUsage(0, null));
        _queries.Setup(q => q.GetOwnActiveCardsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([ContactRequestViewMapperTests.Card(null, true)]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public async Task Eligibility_Unverified_IsEmailNotVerified_BeforeEveryOtherState()
    {
        Ready();

        var result = await Eligibility().HandleAsync(ContactFixture.Requester, ContactFixture.Target, emailVerified: false, Ct);

        result.Value.State.ShouldBe(ContactEligibilityState.EmailNotVerified);
        result.Value.EligibleListings.ShouldBeEmpty();
        _queries.Verify(q => q.GetPairEntriesAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _queries.Verify(q => q.GetUsageAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S6")]
    public async Task Eligibility_Verified_KeepsTheOldStates()
    {
        Ready();

        var result = await Eligibility().HandleAsync(ContactFixture.Requester, ContactFixture.Target, emailVerified: true, Ct);

        result.Value.State.ShouldBe(ContactEligibilityState.Available);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public async Task Eligibility_Unverified_OwnListingAndNotContactableComeFirst()
    {
        Ready();
        var own = await Eligibility().HandleAsync(ContactFixture.Author, ContactFixture.Target, emailVerified: false, Ct);
        _queries.Setup(q => q.GetListingFactsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var missing = await Eligibility().HandleAsync(ContactFixture.Requester, ContactFixture.Target, emailVerified: false, Ct);

        own.Value.State.ShouldBe(ContactEligibilityState.OwnListing);
        missing.Value.State.ShouldBe(ContactEligibilityState.NotContactable);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public async Task EligibilityEndpoint_PassesTheClaimOn()
    {
        Ready();

        var unverified = await ContactRequestsEndpoints.GetEligibilityAsync(ContactFixture.Target, Principal([]), Eligibility(), Ct);
        var verified = await ContactRequestsEndpoints.GetEligibilityAsync(
            ContactFixture.Target, Principal([new Claim("email_verified", "true")]), Eligibility(), Ct);

        unverified.ShouldBeOfType<Ok<ContactEligibility>>().Value!.State.ShouldBe(ContactEligibilityState.EmailNotVerified);
        verified.ShouldBeOfType<Ok<ContactEligibility>>().Value!.State.ShouldBe(ContactEligibilityState.Available);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S2")]
    public void Eligibility_NewState_IsAppendedLast_AndSerialisedByName()
    {
        Enum.GetValues<ContactEligibilityState>().Last().ShouldBe(ContactEligibilityState.EmailNotVerified);
        Enum.GetNames<ContactEligibilityState>().Take(8).ShouldBe(["Available", "OwnListing", "NotContactable", "NoEligibleListing", "RequestOpen", "CoolDown", "AlreadyShared", "DailyLimit"]);
        JsonSerializer.Serialize(new ContactEligibility(ContactEligibilityState.EmailNotVerified, null, null, [], 10), JsonSerializerOptions.Web)
            .ShouldContain("\"state\":\"EmailNotVerified\"");
    }

    // ---- problem and OpenAPI ----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S3")]
    public void Problem_HasTheStableTypeAndTitle_AndSaysNothingAboutOtherPeople()
    {
        var problem = MainProblems.EmailNotVerified();

        problem.StatusCode.ShouldBe(403);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/email-not-verified");
        problem.ProblemDetails.Title.ShouldBe("Verify your e-mail first");
        problem.ProblemDetails.Detail.ShouldBe("Verify your e-mail address to contact other users.");
        problem.ProblemDetails.Extensions.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-013/NFR-OpenApi")]
    [InlineData("/api/contact-requests", "post")]
    [InlineData("/api/my/contact-requests/{id}/accept", "post")]
    public void OpenApi_BothOperations_Document403WithAnExampleAndTheRule(string path, string method)
    {
        var operation = _document["paths"]![path]![method]!;

        var examples = operation["responses"]!["403"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();
        examples["EmailNotVerified"]!["value"]!["type"]!.GetValue<string>().ShouldEndWith("/email-not-verified");
        examples["EmailNotVerified"]!["value"]!["status"]!.GetValue<int>().ShouldBe(403);
        operation["description"]!.GetValue<string>().ShouldContain("email-not-verified");
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-OpenApi")]
    public void OpenApi_Eligibility_MentionsTheNewState()
    {
        _document["paths"]!["/api/listings/{id}/contact-eligibility"]!["get"]!["description"]!.GetValue<string>().ShouldContain("EmailNotVerified");
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public void LogMethod_TakesOnlyTheUserIdAndTheAction()
    {
        var method = typeof(MainLog).GetMethod(nameof(MainLog.ContactRefusedEmailNotVerified))!;

        method.GetParameters().Select(parameter => parameter.Name).ShouldBe(["logger", "userId", "action"]);
    }
}
