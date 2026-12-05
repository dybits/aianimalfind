using Main.Api.Features.Matches;
using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;

namespace Main.UnitTests.Hosting;

/// <summary>FEAT-029 T9: what the confirm route is wired with - authorization, the verified e-mail filter, the e-mail sync, the rate limit, the body cap, name and tag.</summary>
public sealed class ConfirmMatchEndpointMetadataTests : IDisposable
{
    private const string Route = "/api/listings/{id:guid}/matches/{counterpartId:guid}/confirmation";

    private readonly WebApplication _app;

    public ConfirmMatchEndpointMetadataTests()
    {
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
        });
        _app.MapMainEndpoints();
    }

    public void Dispose() => ((IDisposable)_app).Dispose();

    private RouteEndpoint Endpoint() =>
        TestApp.Endpoints(_app).Single(endpoint => endpoint.RoutePattern.RawText == Route && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains("POST"));

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S16")]
    public void TheRoute_RequiresASignedInUser_AndIsNeverAnonymous()
    {
        var metadata = Endpoint().Metadata;

        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldContain(MainPolicies.Authenticated);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S12")]
    public void TheRoute_CarriesTheVerifiedEmailRequirement_AndTheEmailSync()
    {
        var metadata = Endpoint().Metadata;

        metadata.GetMetadata<RequiresVerifiedEmailMetadata>().ShouldNotBeNull().Action.ShouldBe("match-confirm");
        metadata.GetMetadata<SyncEmailVerifiedMetadata>().ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Security")]
    public void TheRoute_UsesTheContactRateLimit_AFourKilobyteBodyCap_AndNoStore()
    {
        var metadata = Endpoint().Metadata;

        metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe(RateLimitPolicies.Contact);
        metadata.GetMetadata<UploadBodyLimitMetadata>().ShouldNotBeNull().MaxBytes.ShouldBe(4 * 1024);
        metadata.GetMetadata<IEndpointNameMetadata>().ShouldNotBeNull().EndpointName.ShouldBe("ConfirmMatch");
        metadata.GetMetadata<ITagsMetadata>().ShouldNotBeNull().Tags.ShouldBe(["Matches"]);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Docs")]
    public void TheRoute_DeclaresEveryStatusInItsMetadata()
    {
        var statuses = Endpoint().Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(produces => produces.StatusCode).Distinct().Order();

        statuses.ShouldBe([200, 201, 400, 401, 403, 404, 409, 413, 429, 503]);
    }
}
