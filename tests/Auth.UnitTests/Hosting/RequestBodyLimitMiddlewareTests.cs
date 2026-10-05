using System.Text.Json;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Hosting;

public sealed class RequestBodyLimitMiddlewareTests
{
    private static async Task<(DefaultHttpContext Context, bool NextCalled, JsonDocument? Body)> InvokeAsync(long? contentLength)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthProblemDetails();
        await using var provider = services.BuildServiceProvider();

        var nextCalled = false;
        var middleware = new RequestBodyLimitMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            provider.GetRequiredService<IProblemDetailsService>());

        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Headers.Accept = "application/json";
        context.Request.ContentLength = contentLength;
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        var body = context.Response.Body.Length == 0 ? null : await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        return (context, nextCalled, body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(8192L)]
    [Trait("AC", "NFR-Security")]
    public async Task Invoke_BodyWithinTheLimit_PassesThrough(long? contentLength)
    {
        var (context, nextCalled, _) = await InvokeAsync(contentLength);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "NFR-Security")]
    public async Task Invoke_BodyOneByteOverTheLimit_Returns413ProblemDetailsAndSkipsTheEndpoint()
    {
        var (context, nextCalled, body) = await InvokeAsync(8193);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(413);
        var root = body.ShouldNotBeNull().RootElement;
        root.GetProperty("status").GetInt32().ShouldBe(413);
        root.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    [Trait("AC", "NFR-Security")]
    public void MaxBodyBytes_Is8Kilobytes()
    {
        RequestBodyLimitMiddleware.MaxBodyBytes.ShouldBe(8192);
    }
}
