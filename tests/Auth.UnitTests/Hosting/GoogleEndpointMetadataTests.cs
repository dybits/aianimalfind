using Auth.Api.Features;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Hosting;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The declared contract of <c>POST /api/auth/google</c> (explicit anonymous access, rate limit, no-store, validation,
/// documentation, status codes) and the switch: it is mapped only when Google sign-in is enabled (404 otherwise).
/// </summary>
public sealed class GoogleEndpointMetadataTests
{
    private const string Route = "/api/auth/google";

    private static WebApplication MapApp(bool? enabled)
    {
        var values = new Dictionary<string, string?>();
        if (enabled is { } flag)
        {
            values["Authentication:Google:Enabled"] = flag ? "true" : "false";
            values["Authentication:Google:ClientId"] = TestGoogleTokens.ClientId;
        }

        var app = TestApp.Create(Environments.Development, services => services.AddAuthGoogle(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
        app.MapAuthEndpoints();
        return app;
    }

    private static RouteEndpoint? GoogleEndpoint(WebApplication app) =>
        TestApp.Endpoints(app).SingleOrDefault(endpoint => endpoint.RoutePattern.RawText == Route);

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public async Task Endpoint_GoogleDisabledByDefault_IsNotMapped()
    {
        await using var app = MapApp(enabled: null);

        GoogleEndpoint(app).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public async Task Endpoint_GoogleExplicitlyDisabled_IsNotMappedAndTheOtherFiveApiRoutesStay()
    {
        await using var app = MapApp(enabled: false);

        GoogleEndpoint(app).ShouldBeNull();
        TestApp.Endpoints(app).Select(endpoint => endpoint.RoutePattern.RawText).ShouldContain("/api/auth/login");
        TestApp.Endpoints(app).Count(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api/auth", StringComparison.Ordinal)).ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public async Task Endpoint_GoogleEnabled_IsMappedAsOneMorePostOperation()
    {
        await using var app = MapApp(enabled: true);

        var endpoint = GoogleEndpoint(app).ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        TestApp.Endpoints(app).Count(candidate => candidate.RoutePattern.RawText!.StartsWith("/api/auth", StringComparison.Ordinal)).ShouldBe(6);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S11")]
    public async Task Endpoint_Google_IsExplicitlyAnonymousAndNotProtectedByAPolicy()
    {
        await using var app = MapApp(enabled: true);

        var metadata = GoogleEndpoint(app)!.Metadata;

        metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        metadata.GetOrderedMetadata<IAuthorizeData>().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public async Task Endpoint_Google_UsesTheGoogleRateLimitPolicy()
    {
        await using var app = MapApp(enabled: true);

        GoogleEndpoint(app)!.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe("google");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Endpoint_Google_ReturnsTokensSoItIsNoStore()
    {
        await using var app = MapApp(enabled: true);

        GoogleEndpoint(app)!.Metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public async Task Endpoint_Google_ValidatesTheBodyBeforeTheHandlerAndAddsTheTraceIdToProblems()
    {
        await using var app = MapApp(enabled: true);

        var metadata = GoogleEndpoint(app)!.Metadata;

        metadata.GetMetadata<ValidatedBodyMetadata>().ShouldNotBeNull().RequestType.ShouldBe(typeof(GoogleSignInRequest));
        metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S11")]
    public async Task Endpoint_Google_HasNameSummaryDescriptionAndTag()
    {
        await using var app = MapApp(enabled: true);

        var metadata = GoogleEndpoint(app)!.Metadata;

        metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName.ShouldBe("GoogleSignIn");
        metadata.GetMetadata<IEndpointSummaryMetadata>()!.Summary.ShouldBe("Sign in with Google");
        var description = metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description;
        description.Length.ShouldBeGreaterThan(200);
        description.ShouldContain("nonce");
        description.ShouldContain("20 requests per minute");
        description.ShouldContain("Retry-After");
        metadata.GetMetadata<ITagsMetadata>()!.Tags.ShouldBe(["Auth"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Endpoint_Google_DeclaresEveryStatusCodeItCanReturn()
    {
        await using var app = MapApp(enabled: true);

        var codes = GoogleEndpoint(app)!.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(metadata => metadata.StatusCode).Distinct().Order().ToList();

        codes.ShouldBe([200, 400, 401, 409, 413, 415, 429, 503]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public void MapAuthEndpoints_WithoutAnyOptionsRegistered_TreatsGoogleAsDisabled()
    {
        using var app = TestApp.Create(Environments.Development);

        AuthEndpoints.IsGoogleEnabled(app).ShouldBeFalse();
    }
}
