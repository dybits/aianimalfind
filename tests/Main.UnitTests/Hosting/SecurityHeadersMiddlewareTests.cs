using Main.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Main.UnitTests.Hosting;

public sealed class SecurityHeadersMiddlewareTests
{
    private static async Task<IHeaderDictionary> RunAsync(string environmentName, string path, Action<HttpContext>? beforeStart = null)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(environmentName);

        var responseFeature = new CapturingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Path = path;

        var middleware = new SecurityHeadersMiddleware(
            ctx =>
            {
                beforeStart?.Invoke(ctx);
                return Task.CompletedTask;
            },
            environment.Object);

        await middleware.InvokeAsync(context);
        await responseFeature.StartAsync();

        return context.Response.Headers;
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("Production", "/api/listings")]
    [InlineData("Development", "/api/listings")]
    [InlineData("Production", "/scalar")]
    public async Task InvokeAsync_AnyResponse_AddsBaselineSecurityHeaders(string environmentName, string path)
    {
        var headers = await RunAsync(environmentName, path);

        headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        headers["X-Frame-Options"].ToString().ShouldBe("DENY");
        headers["Referrer-Policy"].ToString().ShouldBe("no-referrer");
        headers["Content-Security-Policy"].ToString().ShouldBe("default-src 'none'; frame-ancestors 'none'");
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("/scalar")]
    [InlineData("/scalar/v1")]
    [InlineData("/SCALAR/index.html")]
    public async Task InvokeAsync_ScalarPathInDevelopment_OmitsContentSecurityPolicyOnly(string path)
    {
        var headers = await RunAsync("Development", path);

        headers.ContainsKey("Content-Security-Policy").ShouldBeFalse();
        headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        headers["X-Frame-Options"].ToString().ShouldBe("DENY");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task InvokeAsync_PathStartingWithScalarButNotASegment_KeepsContentSecurityPolicy()
    {
        (await RunAsync("Development", "/scalarish"))["Content-Security-Policy"].ToString().ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task InvokeAsync_AnEndpointThatSetItsOwnPolicy_KeepsIt()
    {
        var headers = await RunAsync("Production", "/api/listings/x/photos/y", ctx => ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'");

        headers["Content-Security-Policy"].ToString().ShouldBe("default-src 'none'");
    }

    [Fact]
    public async Task InvokeAsync_PassesTheRequestOn()
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        var called = false;
        var middleware = new SecurityHeadersMiddleware(_ =>
        {
            called = true;
            return Task.CompletedTask;
        }, environment.Object);

        await middleware.InvokeAsync(new DefaultHttpContext());

        called.ShouldBeTrue();
    }

    private sealed class CapturingResponseFeature : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _callbacks = [];

        public override void OnStarting(Func<object, Task> callback, object state) => _callbacks.Add((callback, state));

        public async Task StartAsync()
        {
            foreach (var (callback, state) in _callbacks)
            {
                await callback(state);
            }
        }
    }
}
