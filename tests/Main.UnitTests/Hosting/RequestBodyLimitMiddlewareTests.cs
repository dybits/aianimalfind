using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.Hosting;

public sealed class RequestBodyLimitMiddlewareTests
{
    private const long ThirtyMegabytes = 30L * 1024 * 1024;

    private sealed class FakeMaxBodySizeFeature(bool isReadOnly = false) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => isReadOnly;

        public long? MaxRequestBodySize { get; set; } = RequestBodyLimitMiddleware.DefaultMaxBodyBytes;
    }

    private static async Task<(DefaultHttpContext Context, bool NextCalled, FakeMaxBodySizeFeature Feature)> InvokeAsync(
        long? contentLength,
        bool upload = false,
        bool featureReadOnly = false,
        bool signedIn = true)
    {
        await using var provider = ApiServices.Build();
        var nextCalled = false;
        var problems = provider.GetRequiredService<IProblemDetailsService>();
        var second = new RequestBodyLimitMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            problems,
            raiseLimit: true);
        var middleware = new RequestBodyLimitMiddleware(second.InvokeAsync, problems, raiseLimit: false);

        var context = ApiServices.Context(provider);
        context.Request.ContentLength = contentLength;
        if (signedIn)
        {
            context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity("test"));
        }

        var feature = new FakeMaxBodySizeFeature(featureReadOnly);
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(feature);
        if (upload)
        {
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new UploadBodyLimitMetadata(ThirtyMegabytes)), "upload"));
        }

        await middleware.InvokeAsync(context);
        return (context, nextCalled, feature);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void DefaultLimit_Is64Kilobytes()
    {
        RequestBodyLimitMiddleware.DefaultMaxBodyBytes.ShouldBe(64 * 1024);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S3")]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(65536L)]
    public async Task Invoke_OrdinaryEndpointWithinTheLimit_PassesThroughWithoutRaisingTheLimit(long? contentLength)
    {
        var (context, nextCalled, feature) = await InvokeAsync(contentLength);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(200);
        feature.MaxRequestBodySize.ShouldBe(65536);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Invoke_OrdinaryEndpointOneByteOverTheLimit_Is413AndTheEndpointIsSkipped()
    {
        var (context, nextCalled, _) = await InvokeAsync(65537);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(413);
        using var body = (await ApiServices.BodyAsync(context)).ShouldNotBeNull();
        body.RootElement.GetProperty("status").GetInt32().ShouldBe(413);
        body.RootElement.GetProperty("detail").GetString().ShouldBe("The request body is larger than the allowed limit.");
        body.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Invoke_UploadEndpoint_RaisesTheLimitToThirtyMegabytesForThatRequestOnly()
    {
        var (context, nextCalled, feature) = await InvokeAsync(ThirtyMegabytes, upload: true);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(200);
        feature.MaxRequestBodySize.ShouldBe(ThirtyMegabytes);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Invoke_UploadEndpointOneByteOverThirtyMegabytes_Is413BeforeAnythingReadsTheBody()
    {
        var (context, nextCalled, _) = await InvokeAsync(ThirtyMegabytes + 1, upload: true);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(413);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Invoke_UploadMetadataOnlyAppliesToThatEndpoint()
    {
        var (_, nextCalled, feature) = await InvokeAsync(65537, upload: false);

        nextCalled.ShouldBeFalse();
        feature.MaxRequestBodySize.ShouldBe(65536);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Invoke_AnonymousUpload_KeepsTheDefaultLimitAndStillReachesTheEndpointFor401()
    {
        var (context, nextCalled, feature) = await InvokeAsync(1000, upload: true, signedIn: false);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(200);
        feature.MaxRequestBodySize.ShouldBe(65536);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Invoke_AnonymousUploadAnnouncingMoreThanThirtyMegabytes_Is413()
    {
        var (context, nextCalled, _) = await InvokeAsync(ThirtyMegabytes + 1, upload: true, signedIn: false);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(413);
    }

    [Fact]
    public async Task Invoke_ReadOnlyFeature_IsLeftAlone()
    {
        var (_, nextCalled, feature) = await InvokeAsync(1000, upload: true, featureReadOnly: true);

        nextCalled.ShouldBeTrue();
        feature.MaxRequestBodySize.ShouldBe(65536);
    }
}
