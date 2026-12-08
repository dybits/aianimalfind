using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Main.UnitTests.Hosting;

/// <summary>
/// Authorization and documentation of every mapped endpoint, read from the endpoint metadata of a never-started host: every endpoint
/// either requires authorization (a named policy) or is anonymous on purpose, has the documented rate-limit policy, and carries its
/// OpenAPI name, summary, description, tag and declared responses. The expected table grows with every PR.
/// </summary>
public sealed class EndpointMetadataTests : IDisposable
{
    /// <summary>route, method, anonymous, rate-limit policy, no-store</summary>
    public static TheoryData<string, string, bool, string?, bool> Expected => new()
    {
        { "/api/listings", "GET", true, "search", true },
        { "/api/listings", "POST", false, "upload", true },
        { "/api/listings/{id:guid}", "GET", true, "read", true },
        { "/api/listings/{id:guid}/photos/{photoId:guid}", "GET", true, "photos", false },
        { "/api/my/listings", "GET", false, "read", true },
        { "/api/my/email-preferences", "GET", false, "read", true },
        { "/api/my/email-preferences", "PUT", false, "write", true },
        { "/api/listings/{id:guid}", "PUT", false, "upload", true },
        { "/api/listings/{id:guid}/close", "POST", false, "write", true },
        { "/api/listings/{id:guid}/reopen", "POST", false, "write", true },
        { "/api/listings/{id:guid}", "DELETE", false, "write", true },
        { "/api/listings/{id:guid}/reports", "POST", false, "write", true },
        { "/api/listings/{id:guid}/chip-matches", "GET", false, "read", true },
        { "/api/listings/{id:guid}/matches", "GET", false, "read", true },
        { "/api/listings/{id:guid}/matches/{counterpartId:guid}/dismissal", "POST", false, "write", true },
        { "/api/listings/{id:guid}/matches/{counterpartId:guid}/dismissal", "DELETE", false, "write", true },
        { "/api/listings/{id:guid}/matches/{counterpartId:guid}/confirmation", "POST", false, "contact", true },
        { "/api/moderation/reports", "GET", false, "moderation", true },
        { "/api/moderation/listings/{id:guid}", "GET", false, "moderation", true },
        { "/api/moderation/listings/{id:guid}/matches", "GET", false, "moderation", true },
        { "/api/moderation/listings/{id:guid}/remove", "POST", false, "moderation", true },
        { "/api/moderation/listings/{id:guid}/restore", "POST", false, "moderation", true },
        { "/api/moderation/listings/{id:guid}/dismiss-reports", "POST", false, "moderation", true },
        { "/api/moderation/match-feedback/weekly", "GET", false, "moderation", true },
        { "/api/listings/{id:guid}/contact-eligibility", "GET", false, "read", true },
        { "/api/contact-requests", "POST", false, "contact", true },
        { "/api/my/contact-requests", "GET", false, "read", true },
        { "/api/my/contact-requests/summary", "GET", false, "read", true },
        { "/api/my/contact-requests/{id:guid}", "GET", false, "read", true },
        { "/api/my/contact-requests/{id:guid}/withdraw", "POST", false, "write", true },
        { "/api/my/contact-requests/{id:guid}/accept", "POST", false, "write", true },
        { "/api/my/contact-requests/{id:guid}/decline", "POST", false, "write", true },
    };

    private readonly WebApplication _app;

    public EndpointMetadataTests()
    {
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
        });
        _app.MapMainEndpoints();
        _app.MapMainHealthChecks();
    }

    public void Dispose() => ((IDisposable)_app).Dispose();

    /// <summary>The route without the trailing slash that a mapped group root carries (the matcher treats both alike).</summary>
    private static string Route(RouteEndpoint endpoint) => endpoint.RoutePattern.RawText!.TrimEnd('/');

    private List<RouteEndpoint> ApiEndpoints() =>
        TestApp.Endpoints(_app).Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)).ToList();

    private RouteEndpoint Find(string route, string method) =>
        ApiEndpoints().Single(endpoint =>
            Route(endpoint) == route
            && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(method));

    [Theory]
    [Trait("AC", "FEAT-016/US-3/S1")]
    [InlineData("POST")]
    [InlineData("PUT")]
    public void CreateAndEditEndpoints_DescribeThatTheTextGoesToTheAiAnalysis(string method)
    {
        var route = method == "POST" ? "/api/listings" : "/api/listings/{id:guid}";

        var description = Find(route, method).Metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description;

        description.ShouldContain("AI analysis");
        description.ShouldContain("phone numbers, links and @handles are removed");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    [Trait("AC", "FEAT-008/US-5/S4")]
    public void TheMappedApiEndpoints_AreExactlyTheExpectedTable()
    {
        ApiEndpoints()
            .Select(endpoint => (Route(endpoint), endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single()))
            .ShouldBe(
            [
                ("/api/listings", "GET"),
                ("/api/listings", "POST"),
                ("/api/listings/{id:guid}", "GET"),
                ("/api/listings/{id:guid}/photos/{photoId:guid}", "GET"),
                ("/api/my/listings", "GET"),
                ("/api/my/email-preferences", "GET"),
                ("/api/my/email-preferences", "PUT"),
                ("/api/listings/{id:guid}", "PUT"),
                ("/api/listings/{id:guid}/close", "POST"),
                ("/api/listings/{id:guid}/reopen", "POST"),
                ("/api/listings/{id:guid}", "DELETE"),
                ("/api/listings/{id:guid}/reports", "POST"),
                ("/api/listings/{id:guid}/chip-matches", "GET"),
                ("/api/listings/{id:guid}/matches", "GET"),
                ("/api/listings/{id:guid}/matches/{counterpartId:guid}/dismissal", "POST"),
                ("/api/listings/{id:guid}/matches/{counterpartId:guid}/dismissal", "DELETE"),
                ("/api/listings/{id:guid}/matches/{counterpartId:guid}/confirmation", "POST"),
                ("/api/moderation/reports", "GET"),
                ("/api/moderation/listings/{id:guid}", "GET"),
                ("/api/moderation/listings/{id:guid}/matches", "GET"),
                ("/api/moderation/listings/{id:guid}/remove", "POST"),
                ("/api/moderation/listings/{id:guid}/restore", "POST"),
                ("/api/moderation/listings/{id:guid}/dismiss-reports", "POST"),
                ("/api/moderation/match-feedback/weekly", "GET"),
                ("/api/listings/{id:guid}/contact-eligibility", "GET"),
                ("/api/contact-requests", "POST"),
                ("/api/my/contact-requests", "GET"),
                ("/api/my/contact-requests/summary", "GET"),
                ("/api/my/contact-requests/{id:guid}", "GET"),
                ("/api/my/contact-requests/{id:guid}/withdraw", "POST"),
                ("/api/my/contact-requests/{id:guid}/accept", "POST"),
                ("/api/my/contact-requests/{id:guid}/decline", "POST"),
            ],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void EveryEndpoint_EitherRequiresAuthorizationOrIsAnonymousOnPurpose()
    {
        foreach (var endpoint in TestApp.Endpoints(_app))
        {
            var requires = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any();
            var anonymous = TestApp.AllowsAnonymous(endpoint);

            (requires || anonymous).ShouldBeTrue($"{endpoint.RoutePattern.RawText} has no explicit authorization");
            (requires && anonymous).ShouldBeFalse($"{endpoint.RoutePattern.RawText} is both protected and anonymous");
        }
    }

    [Theory]
    [MemberData(nameof(Expected))]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void Endpoint_HasTheExpectedAuthorizationRateLimitAndCaching(string route, string method, bool anonymous, string? rateLimit, bool noStore)
    {
        var endpoint = Find(route, method);

        TestApp.AllowsAnonymous(endpoint).ShouldBe(anonymous);
        if (!anonymous)
        {
            var policy = route.StartsWith("/api/moderation", StringComparison.Ordinal) ? MainPolicies.Moderator : MainPolicies.Authenticated;
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldContain(policy);
        }

        endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()!.PolicyName.ShouldBe(rateLimit);
        (endpoint.Metadata.GetMetadata<NoStoreMetadata>() is not null).ShouldBe(noStore);
        endpoint.Metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
    }

    [Theory]
    [MemberData(nameof(Expected))]
    [Trait("AC", "FEAT-005/NFR-Docs")]
    public void Endpoint_IsDocumented(string route, string method, bool anonymous, string? rateLimit, bool noStore)
    {
        var endpoint = Find(route, method);

        endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName.ShouldNotBeNullOrWhiteSpace();
        endpoint.Metadata.GetMetadata<IEndpointSummaryMetadata>()!.Summary.ShouldNotBeNullOrWhiteSpace();
        endpoint.Metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description.Length.ShouldBeGreaterThan(80);
        endpoint.Metadata.GetMetadata<ITagsMetadata>()!.Tags.ShouldNotBeEmpty();
        var produces = endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(p => p.StatusCode).ToList();
        produces.ShouldContain(StatusCodes.Status429TooManyRequests);
        (anonymous, rateLimit, noStore).ShouldNotBe((true, null, true));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    [Trait("AC", "FEAT-005/US-7/S8")]
    [Trait("AC", "FEAT-005/US-8/S4")]
    [Trait("AC", "FEAT-008/US-5/S6")]
    public void EveryModerationEndpoint_IsBehindTheModeratorPolicy_SoAVisitorGets401AndAUserGets403()
    {
        var moderation = ApiEndpoints().Where(endpoint => Route(endpoint).StartsWith("/api/moderation", StringComparison.Ordinal)).ToList();

        moderation.Count.ShouldBe(7);
        foreach (var endpoint in moderation)
        {
            TestApp.AllowsAnonymous(endpoint).ShouldBeFalse();
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([MainPolicies.Moderator]);
            endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()!.PolicyName.ShouldBe("moderation");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S5")]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void TheReportEndpoint_RequiresASignedInUser_SoAVisitorGets401()
    {
        var endpoint = Find("/api/listings/{id:guid}/reports", "POST");

        TestApp.AllowsAnonymous(endpoint).ShouldBeFalse();
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([MainPolicies.Authenticated]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void OnlyTheCreateAndEditEndpoints_RaiseTheBodyLimit_ToTheConfiguredRequestSize()
    {
        var withLimit = ApiEndpoints()
            .Where(endpoint => endpoint.Metadata.GetMetadata<UploadBodyLimitMetadata>() is { MaxBytes: > RequestBodyLimitMiddleware.DefaultMaxBodyBytes })
            .ToList();

        withLimit.Select(endpoint => (Route(endpoint), endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single()))
            .ShouldBe([("/api/listings", "POST"), ("/api/listings/{id:guid}", "PUT")], ignoreOrder: true);
        foreach (var endpoint in withLimit)
        {
            endpoint.Metadata.GetMetadata<UploadBodyLimitMetadata>()!.MaxBytes.ShouldBe(30L * 1024 * 1024);
            endpoint.Metadata.GetMetadata<IAntiforgeryMetadata>()!.RequiresValidation.ShouldBeFalse();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void TheBodyLimitFollowsTheConfiguration()
    {
        using var app = TestApp.Create(Environments.Development, services =>
        {
            services.AddOptions<Main.Application.Listings.ListingsOptions>().Configure(options => options.MaxRequestBytes = 10_000_000);
        });
        app.MapMainEndpoints();

        var create = TestApp.Endpoints(app).Single(endpoint => Route(endpoint) == "/api/listings" && endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains("POST"));

        create.Metadata.GetMetadata<UploadBodyLimitMetadata>()!.MaxBytes.ShouldBe(10_000_000);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void PhotoResponses_AreNotMarkedNoStoreByTheFilterBecauseTheEndpointSetsItsOwnCachePolicy()
    {
        Find("/api/listings/{id:guid}/photos/{photoId:guid}", "GET").Metadata.GetMetadata<NoStoreMetadata>().ShouldBeNull();
    }
}
