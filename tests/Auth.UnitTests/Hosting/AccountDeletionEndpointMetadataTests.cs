using System.Security.Claims;
using Auth.Api.Features;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The declared contract of the two account deletion endpoints (FEAT-010): the Authenticated policy and no anonymous door, the
/// authorization matrix, the rate limit, no-store, trace id, the Account tag, documented status codes, the 4 KB body cap and the validation marker.
/// </summary>
public sealed class AccountDeletionEndpointMetadataTests : IAsyncLifetime
{
    private const string Route = "/api/auth/me/deletion";

    private WebApplication _app = null!;
    private List<RouteEndpoint> _endpoints = [];
    private ServiceProvider _authorization = null!;

    public ValueTask InitializeAsync()
    {
        _app = TestApp.Create(Environments.Development);
        _app.MapAuthEndpoints();
        _endpoints = TestApp.Endpoints(_app);
        _authorization = TestAuthorization.Provider(TestPrincipals.DatabaseMatchingTheTokens());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _authorization.DisposeAsync();
        await _app.DisposeAsync();
    }

    private RouteEndpoint Endpoint(string method) =>
        _endpoints.Single(endpoint => endpoint.RoutePattern.RawText == Route
            && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(method));

    public static TheoryData<string> Methods() => new() { "GET", "POST" };

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public void Route_IsOneRoute_WithGetAndPost_AndNoIdInThePath()
    {
        _endpoints.Where(endpoint => endpoint.RoutePattern.RawText == Route).Count().ShouldBe(2);
        Route.ShouldNotContain("{");
        AccountDeletionEndpoints.Route.ShouldBe("/deletion");
        _endpoints.Where(endpoint => endpoint.RoutePattern.RawText!.Contains("deletion", StringComparison.Ordinal)).ShouldAllBe(endpoint => endpoint.RoutePattern.Parameters.Count == 0);
    }

    [Theory]
    [MemberData(nameof(Methods))]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public void Endpoint_RequiresTheAuthenticatedPolicy_AndHasNoAnonymousDoor(string method)
    {
        var metadata = Endpoint(method).Metadata;

        metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([AuthPolicies.Authenticated]);
        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Methods))]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task Endpoint_AuthorizationMatrix_OnlyASignedInCallerPasses_AndAllRolesAreEqual(string method)
    {
        var authorization = _authorization.GetRequiredService<IAuthorizationService>();
        var policy = Endpoint(method).Metadata.GetOrderedMetadata<IAuthorizeData>().Single().Policy!;

        var results = new Dictionary<string, bool>();
        foreach (var (name, principal) in TestPrincipals.All())
        {
            results[name] = (await authorization.AuthorizeAsync(principal, null, policy)).Succeeded;
        }

        results.ShouldBe(new Dictionary<string, bool>
        {
            ["anonymous"] = false,
            ["user"] = true,
            ["other user"] = true,
            ["moderator"] = true,
            ["admin"] = true,
        });
    }

    [Theory]
    [MemberData(nameof(Methods))]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Endpoint_IsThrottledOnTheSharedPolicy_NoStore_AndAddsTheTraceId(string method)
    {
        var metadata = Endpoint(method).Metadata;

        metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe("account-deletion");
        metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
        metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
    }

    [Theory]
    [InlineData("GET", "GetAccountDeletionInfo")]
    [InlineData("POST", "DeleteAccount")]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Endpoint_HasNameSummaryDescriptionAndTheAccountTag(string method, string name)
    {
        var metadata = Endpoint(method).Metadata;

        metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName.ShouldBe(name);
        metadata.GetMetadata<IEndpointSummaryMetadata>()!.Summary.ShouldNotBeNullOrWhiteSpace();
        metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description.Length.ShouldBeGreaterThan(200);
        metadata.GetMetadata<ITagsMetadata>()!.Tags.ShouldBe(["Account"]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Endpoint_Descriptions_StateThePointOfNoReturnTheTokenWindowAndWhatIsDeletedAndKept()
    {
        var text = Endpoint("POST").Metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description;

        text.ShouldContain("CANNOT BE UNDONE");
        text.ShouldContain("15 minutes");
        text.ShouldContain("Deleted:");
        text.ShouldContain("Kept:");
        text.ShouldContain("last Admin");
        text.ShouldContain("4 KB");
    }

    [Theory]
    [InlineData("GET", new[] { 200, 401, 410, 429, 503 })]
    [InlineData("POST", new[] { 200, 400, 401, 409, 410, 413, 415, 429, 503 })]
    [Trait("AC", "FEAT-010/NFR-OpenApi")]
    public void Endpoint_DeclaresEveryStatusCodeItCanReturn(string method, int[] expected)
    {
        Endpoint(method).Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(metadata => metadata.StatusCode).Distinct().Order()
            .ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Post_HasABodyValidatedBeforeTheHandler_AndAFourKilobyteCap()
    {
        var metadata = Endpoint("POST").Metadata;

        metadata.GetMetadata<ValidatedBodyMetadata>().ShouldNotBeNull().RequestType.ShouldBe(typeof(DeleteAccountRequest));
        metadata.GetMetadata<BodyLimitMetadata>().ShouldNotBeNull().MaxBytes.ShouldBe(4096);
        Endpoint("GET").Metadata.GetMetadata<BodyLimitMetadata>().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public async Task BodyLimitFilter_AnnouncedBodyAbove4Kb_Is413BeforeTheHandlerRuns()
    {
        var context = new DefaultHttpContext();
        context.Request.ContentLength = 4097;
        var reached = false;

        var result = await new BodyLimitFilter(4096).InvokeAsync(
            new DefaultEndpointFilterInvocationContext(context),
            _ =>
            {
                reached = true;
                return ValueTask.FromResult<object?>(null);
            });

        reached.ShouldBeFalse();
        var problem = result.ShouldBeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>();
        problem.StatusCode.ShouldBe(413);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public async Task BodyLimitFilter_BodyWithinTheCap_PassesAndLowersTheKestrelLimitForChunkedBodies()
    {
        var feature = new Mock<IHttpMaxRequestBodySizeFeature>();
        feature.SetupGet(f => f.IsReadOnly).Returns(false);
        feature.SetupGet(f => f.MaxRequestBodySize).Returns(8192);
        feature.SetupSet(f => f.MaxRequestBodySize = 4096).Verifiable();
        var context = new DefaultHttpContext();
        context.Features.Set(feature.Object);
        context.Request.ContentLength = 100;
        var reached = false;

        await new BodyLimitFilter(4096).InvokeAsync(
            new DefaultEndpointFilterInvocationContext(context),
            _ =>
            {
                reached = true;
                return ValueTask.FromResult<object?>(null);
            });

        reached.ShouldBeTrue();
        feature.Verify();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public void Principal_WithoutSubject_IsNotAnAccount()
    {
        AccountDeletionSupport.TryGetCaller(TestPrincipals.WithoutSubject(), out _).ShouldBeFalse();
        AccountDeletionSupport.TryGetCaller(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", TestPrincipals.AnnaId.ToString("D"))], "Bearer")), out var id).ShouldBeTrue();
        id.ShouldBe(TestPrincipals.AnnaId);
    }
}
