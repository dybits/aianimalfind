using Auth.Api.Features;
using Auth.Api.Features.Users;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Hosting;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The declared contract of the three role management endpoints: Admin policy (no anonymous door), rate limit, no-store, trace id,
/// the Users tag, documentation, status codes, the GUID route constraint and the marker used to audit denied calls.
/// </summary>
public sealed class UsersEndpointMetadataTests : IAsyncLifetime
{
    private const string ListRoute = "/api/auth/users";
    private const string GrantRoute = "/api/auth/users/{userId:guid}/roles";
    private const string RevokeRoute = "/api/auth/users/{userId:guid}/roles/{role}";

    private static readonly string[] _routes = [ListRoute, GrantRoute, RevokeRoute];

    private WebApplication _app = null!;
    private List<RouteEndpoint> _endpoints = [];

    public ValueTask InitializeAsync()
    {
        _app = TestApp.Create(Environments.Development);
        _app.MapAuthEndpoints();
        _endpoints = TestApp.Endpoints(_app);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private RouteEndpoint Endpoint(string route) => _endpoints.Single(endpoint => endpoint.RoutePattern.RawText == route);

    [Theory]
    [InlineData(ListRoute, "GET")]
    [InlineData(GrantRoute, "POST")]
    [InlineData(RevokeRoute, "DELETE")]
    [Trait("AC", "FEAT-003/US-5/S9")]
    public void Endpoint_HasTheDocumentedHttpMethod(string route, string method)
    {
        Endpoint(route).Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe([method]);
    }

    [Theory]
    [InlineData(ListRoute)]
    [InlineData(GrantRoute)]
    [InlineData(RevokeRoute)]
    [Trait("AC", "FEAT-003/US-5/S7")]
    [Trait("AC", "FEAT-003/US-5/S9")]
    [Trait("AC", "FEAT-003/US-10/S5")]
    public void Endpoint_RequiresTheAdminPolicyAndHasNoAnonymousDoor(string route)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([AuthPolicies.Admin]);
        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
    }

    [Theory]
    [InlineData(ListRoute)]
    [InlineData(GrantRoute)]
    [InlineData(RevokeRoute)]
    [Trait("AC", "FEAT-003/US-5/S13")]
    [Trait("AC", "FEAT-003/US-10/S6")]
    public void Endpoint_IsThrottledPerCallerNoStoreAndAddsTheTraceId(string route)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe("role-management");
        metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
        metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
    }

    [Theory]
    [InlineData(ListRoute, RoleOperation.Lookup)]
    [InlineData(GrantRoute, RoleOperation.Grant)]
    [InlineData(RevokeRoute, RoleOperation.Revoke)]
    [Trait("AC", "FEAT-003/US-5/S8")]
    [Trait("AC", "FEAT-003/US-6/S9")]
    public void Endpoint_CarriesTheMarkerThatMakesADeniedCallAudited(string route, RoleOperation operation)
    {
        Endpoint(route).Metadata.GetMetadata<RoleManagementAuditMetadata>().ShouldNotBeNull().Operation.ShouldBe(operation);
    }

    [Theory]
    [InlineData(ListRoute, "ListUsers", "Find users")]
    [InlineData(GrantRoute, "GrantRole", "Grant a role")]
    [InlineData(RevokeRoute, "RevokeRole", "Revoke a role")]
    [Trait("AC", "FEAT-003/US-8/S4")]
    public void Endpoint_HasNameSummaryDescriptionAndTheUsersTag(string route, string name, string summary)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName.ShouldBe(name);
        metadata.GetMetadata<IEndpointSummaryMetadata>()!.Summary.ShouldBe(summary);
        metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description.Length.ShouldBeGreaterThan(300);
        metadata.GetMetadata<ITagsMetadata>()!.Tags.ShouldBe(["Users"]);
    }

    [Theory]
    [InlineData(GrantRoute)]
    [InlineData(RevokeRoute)]
    [Trait("AC", "FEAT-003/US-8/S4")]
    public void RoleEndpoint_Description_StatesTheFifteenMinuteWindowAndThatARevokeEndsTheSessions(string route)
    {
        var description = Endpoint(route).Metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description;

        description.ShouldContain("Role grants take effect at the next refresh or login");
        description.ShouldContain("a revoke also ends all the user's refresh sessions");
        description.ShouldContain("Access tokens issued earlier stay valid until they expire (at most 15 minutes)");
        description.ShouldContain("30 requests per minute");
        description.ShouldContain("Retry-After");
    }

    [Theory]
    [InlineData(ListRoute, new[] { 200, 400, 401, 403, 429 })]
    [InlineData(GrantRoute, new[] { 200, 400, 401, 403, 404, 409, 413, 415, 429 })]
    [InlineData(RevokeRoute, new[] { 200, 400, 401, 403, 404, 409, 429 })]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void Endpoint_DeclaresEveryStatusCodeItCanReturn(string route, int[] expected)
    {
        Endpoint(route).Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(metadata => metadata.StatusCode).Distinct().Order().ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-10/S3")]
    public void ListEndpoint_ValidatesItsQueryBeforeTheHandler()
    {
        Endpoint(ListRoute).Metadata.GetMetadata<ValidatedBodyMetadata>().ShouldNotBeNull().RequestType.ShouldBe(typeof(ListUsersRequest));
    }

    [Theory]
    [InlineData(GrantRoute)]
    [InlineData(RevokeRoute)]
    [Trait("AC", "FEAT-003/US-5/S12")]
    public void RoleRoute_UserIdMustBeAGuid_AnythingElseDoesNotMatchTheRouteAtAll(string route)
    {
        var parameter = Endpoint(route).RoutePattern.Parameters.Single(candidate => candidate.Name == "userId");

        parameter.ParameterPolicies.Select(policy => policy.Content).ShouldBe(["guid"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S12")]
    public void RoleRoutes_NoPatternIsEmptyOrEndsWithASlash()
    {
        _routes.ShouldAllBe(route => _endpoints.Any(endpoint => endpoint.RoutePattern.RawText == route));
        _endpoints.Select(endpoint => endpoint.RoutePattern.RawText!).ShouldAllBe(route => route == "/" || !route.EndsWith('/'));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S4")]
    public void RevokeRoute_RoleIsARouteValueSoTheBodyIsNeverRead()
    {
        Endpoint(RevokeRoute).RoutePattern.Parameters.Select(parameter => parameter.Name).ShouldBe(["userId", "role"]);
        Endpoint(RevokeRoute).Metadata.GetMetadata<IAcceptsMetadata>().ShouldBeNull();
    }
}
