using Auth.Api.Features;
using Auth.Api.Features.Login;
using Auth.Api.Features.Register;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The declared contract of every Auth endpoint (names, documentation, status codes, authorization, rate limits and
/// filter markers), read from the metadata of the endpoints mapped on a never-started host.
/// </summary>
public sealed class EndpointMetadataTests : IAsyncLifetime
{
    private static readonly (string Method, string Route, string Name)[] _operations =
    [
        ("POST", "/api/auth/register", "Register"),
        ("POST", "/api/auth/login", "Login"),
        ("POST", "/api/auth/refresh", "Refresh"),
        ("POST", "/api/auth/logout", "Logout"),
        ("GET", "/api/auth/me", "GetMe"),
        ("GET", "/.well-known/jwks.json", "GetJwks"),
        ("GET", "/api/auth/users", "ListUsers"),
        ("POST", "/api/auth/users/{userId:guid}/roles", "GrantRole"),
        ("DELETE", "/api/auth/users/{userId:guid}/roles/{role}", "RevokeRole"),
    ];

    // FEAT-010: the two account deletion operations share one route (GET and POST) and are covered by AccountDeletionEndpointTests.
    private const string DeletionRoute = "/api/auth/me/deletion";

    // FEAT-013: the two e-mail verification operations are covered by EmailVerificationEndpointMetadataTests.
    private static readonly string[] _verificationRoutes = ["/api/auth/email-verification/confirm", "/api/auth/me/email-verification"];

    private WebApplication _app = null!;
    private List<RouteEndpoint> _endpoints = [];

    public ValueTask InitializeAsync()
    {
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddAuthHealthChecks();
            services.AddAuthOpenApi();
        });
        _app.MapAuthEndpoints();
        _app.MapAuthHealthChecks();
        _app.MapAuthApiDocs();
        _endpoints = TestApp.Endpoints(_app);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private RouteEndpoint Endpoint(string route) =>
        _endpoints.Single(endpoint => endpoint.RoutePattern.RawText == route);

    private static int[] DeclaredStatusCodes(Endpoint endpoint) =>
        [.. endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(metadata => metadata.StatusCode).Distinct().Order()];

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Endpoints_Mapped_AreExactlyTheNineApiOperationsAndTheTwoDeletionOperationsWithTheirHttpMethods()
    {
        var apiRoutes = _endpoints
            .Select(endpoint => endpoint.RoutePattern.RawText!)
            .Where(route => route is not ("/health" or "/alive") && !route.Contains("openapi", StringComparison.Ordinal) && !route.Contains("scalar", StringComparison.Ordinal))
            .ToList();

        apiRoutes.ShouldBe([.. _operations.Select(operation => operation.Route), DeletionRoute, DeletionRoute, .. _verificationRoutes], ignoreOrder: true);
        foreach (var (method, route, _) in _operations)
        {
            Endpoint(route).Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe([method]);
        }
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Endpoints_Mapped_EveryRouteIsAuthorizedExplicitly()
    {
        foreach (var (_, route, _) in _operations)
        {
            var metadata = Endpoint(route).Metadata;
            var anonymous = metadata.GetMetadata<IAllowAnonymous>() is not null;
            var protectedByPolicy = metadata.GetOrderedMetadata<IAuthorizeData>().Any();

            (anonymous ^ protectedByPolicy).ShouldBeTrue($"{route} must be either anonymous or protected, not both and not neither");
        }
    }

    [Theory]
    [InlineData("/api/auth/register", "Register")]
    [InlineData("/api/auth/login", "Login")]
    [InlineData("/api/auth/refresh", "Refresh")]
    [InlineData("/api/auth/logout", "Logout")]
    [InlineData("/api/auth/me", "GetMe")]
    [InlineData("/.well-known/jwks.json", "GetJwks")]
    [InlineData("/api/auth/users", "ListUsers")]
    [InlineData("/api/auth/users/{userId:guid}/roles", "GrantRole")]
    [InlineData("/api/auth/users/{userId:guid}/roles/{role}", "RevokeRole")]
    [Trait("AC", "US-3/S2")]
    public void Endpoint_Documented_HasNameSummaryDescriptionAndTag(string route, string name)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName.ShouldBe(name);
        metadata.GetMetadata<IEndpointSummaryMetadata>()!.Summary.ShouldNotBeNullOrWhiteSpace();
        metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description.Length.ShouldBeGreaterThan(40);
        metadata.GetMetadata<ITagsMetadata>()!.Tags.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("/api/auth/register", new[] { 201, 400, 409, 413, 415, 429, 500 })]
    [InlineData("/api/auth/login", new[] { 200, 400, 401, 413, 415, 429 })]
    [InlineData("/api/auth/refresh", new[] { 200, 400, 401, 413, 415, 429 })]
    [InlineData("/api/auth/logout", new[] { 204, 400, 401, 413, 415, 429 })]
    [InlineData("/api/auth/me", new[] { 200, 401 })]
    [InlineData("/.well-known/jwks.json", new[] { 200 })]
    [InlineData("/api/auth/users", new[] { 200, 400, 401, 403, 429 })]
    [InlineData("/api/auth/users/{userId:guid}/roles", new[] { 200, 400, 401, 403, 404, 409, 413, 415, 429 })]
    [InlineData("/api/auth/users/{userId:guid}/roles/{role}", new[] { 200, 400, 401, 403, 404, 409, 429 })]
    [Trait("AC", "US-3/S2")]
    public void Endpoint_Documented_DeclaresEveryStatusCodeItCanReturn(string route, int[] expected)
    {
        DeclaredStatusCodes(Endpoint(route)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("/api/auth/register")]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/refresh")]
    [InlineData("/.well-known/jwks.json")]
    [Trait("AC", "US-4/S8")]
    public void Endpoint_Public_IsExplicitlyAnonymous(string route)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        metadata.GetOrderedMetadata<IAuthorizeData>().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/api/auth/logout")]
    [InlineData("/api/auth/me")]
    [Trait("AC", "US-8/S6")]
    public void Endpoint_Protected_RequiresTheAuthenticatedPolicyAndIsNotAnonymous(string route)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([AuthPolicies.Authenticated]);
        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
    }

    [Theory]
    [InlineData("/api/auth/register", "register")]
    [InlineData("/api/auth/login", "login")]
    [InlineData("/api/auth/refresh", "refresh")]
    [InlineData("/api/auth/logout", "refresh")]
    [Trait("AC", "US-6/S4")]
    public void Endpoint_Throttled_UsesItsRateLimitPolicy(string route, string policy)
    {
        Endpoint(route).Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe(policy);
    }

    [Theory]
    [InlineData("/api/auth/me")]
    [InlineData("/.well-known/jwks.json")]
    [Trait("AC", "US-6/S4")]
    public void Endpoint_ReadOnly_HasNoRateLimitPolicy(string route)
    {
        Endpoint(route).Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldBeNull();
    }

    [Theory]
    [InlineData("/api/auth/register")]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/me")]
    [Trait("AC", "NFR-Security")]
    public void Endpoint_ReturningTokensOrAccountData_IsNoStore(string route)
    {
        Endpoint(route).Metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/auth/logout")]
    [InlineData("/.well-known/jwks.json")]
    [Trait("AC", "NFR-Security")]
    public void Endpoint_WithoutAccountData_IsNotMarkedNoStore(string route)
    {
        Endpoint(route).Metadata.GetMetadata<NoStoreMetadata>().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Jwks_Endpoint_IsPubliclyCachedForFiveMinutes()
    {
        Endpoint("/.well-known/jwks.json").Metadata.GetMetadata<PublicCacheMetadata>().ShouldNotBeNull().MaxAge.ShouldBe(TimeSpan.FromMinutes(5));
    }

    [Theory]
    [InlineData("/api/auth/register", typeof(RegisterRequest))]
    [InlineData("/api/auth/login", typeof(LoginRequest))]
    [Trait("AC", "US-4/S5")]
    public void Endpoint_WithCredentialsInTheBody_ValidatesItBeforeTheHandler(string route, Type request)
    {
        Endpoint(route).Metadata.GetMetadata<ValidatedBodyMetadata>().ShouldNotBeNull().RequestType.ShouldBe(request);
    }

    [Theory]
    [InlineData("/api/auth/register")]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    [InlineData("/api/auth/me")]
    [InlineData("/api/auth/users")]
    [InlineData("/api/auth/users/{userId:guid}/roles")]
    [InlineData("/api/auth/users/{userId:guid}/roles/{role}")]
    [Trait("AC", "US-5/S3")]
    public void Endpoint_UnderTheAuthGroup_AddsTheTraceIdToProblemResults(string route)
    {
        Endpoint(route).Metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void HealthAndDocsEndpoints_Mapped_AreNotApiOperationsAndStayAnonymous()
    {
        var infrastructure = _endpoints
            .Where(endpoint => endpoint.RoutePattern.RawText != DeletionRoute && !_verificationRoutes.Contains(endpoint.RoutePattern.RawText) && _operations.All(operation => operation.Route != endpoint.RoutePattern.RawText))
            .ToList();

        infrastructure.ShouldNotBeEmpty();
        infrastructure.ShouldAllBe(endpoint => TestApp.AllowsAnonymous(endpoint));
        infrastructure
            .Where(endpoint => endpoint.RoutePattern.RawText is "/health" or "/alive")
            .ShouldAllBe(endpoint => endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription);
    }
}
