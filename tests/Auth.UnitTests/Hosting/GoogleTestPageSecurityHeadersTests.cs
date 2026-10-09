using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The security headers of the Google sign-in test page: relaxed for exactly its two paths in Development (the policy that
/// Google Identity Services needs), strict everywhere else and in every other environment, and never unsafe.
/// </summary>
public sealed class GoogleTestPageSecurityHeadersTests
{
    private static async Task<IHeaderDictionary> RunAsync(string environmentName, string path)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(environmentName);

        var responseFeature = new CapturingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Path = path;

        await new SecurityHeadersMiddleware(_ => Task.CompletedTask, environment.Object).InvokeAsync(context);
        await responseFeature.StartAsync();

        return context.Response.Headers;
    }

    [Theory]
    [InlineData("/dev/google-signin")]
    [InlineData("/dev/google-signin.js")]
    [InlineData("/DEV/Google-Signin")]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task InvokeAsync_GoogleTestPageInDevelopment_GetsThePolicyThatGoogleIdentityServicesNeeds(string path)
    {
        var headers = await RunAsync("Development", path);

        headers["Content-Security-Policy"].ToString().ShouldBe(SecurityHeadersMiddleware.GoogleTestPagePolicy);
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin-allow-popups");
        headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        headers["X-Frame-Options"].ToString().ShouldBe("DENY");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void GoogleTestPagePolicy_FollowsGoogleGuidanceAndNeverAllowsInlineScriptOrEval()
    {
        var policy = SecurityHeadersMiddleware.GoogleTestPagePolicy;

        policy.ShouldContain("script-src 'self' https://accounts.google.com/gsi/client");
        policy.ShouldContain("frame-src https://accounts.google.com/gsi/");
        policy.ShouldContain("connect-src 'self' https://accounts.google.com/gsi/");
        policy.ShouldContain("style-src https://accounts.google.com/gsi/style");
        policy.ShouldContain("default-src 'none'");
        policy.ShouldContain("frame-ancestors 'none'");
        policy.ShouldContain("base-uri 'none'");
        policy.ShouldNotContain("unsafe-inline");
        policy.ShouldNotContain("unsafe-eval");
        policy.ShouldNotContain("*");
        policy.ShouldNotContain("http:");
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/google")]
    [InlineData("/dev/google-signin-evil")]
    [InlineData("/dev/google-signin/extra")]
    [InlineData("/dev/other")]
    [InlineData("/")]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task InvokeAsync_OtherPathsInDevelopment_KeepTheStrictHeaders(string path)
    {
        var headers = await RunAsync("Development", path);

        headers["Content-Security-Policy"].ToString().ShouldBe(SecurityHeadersMiddleware.ContentSecurityPolicy);
        headers["Referrer-Policy"].ToString().ShouldBe("no-referrer");
        headers.ContainsKey("Cross-Origin-Opener-Policy").ShouldBeFalse();
    }

    [Theory]
    [InlineData("Production", "/dev/google-signin")]
    [InlineData("Production", "/dev/google-signin.js")]
    [InlineData("Staging", "/dev/google-signin")]
    [InlineData("Test", "/dev/google-signin.js")]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task InvokeAsync_GoogleTestPagePathOutsideDevelopment_KeepsTheStrictHeaders(string environmentName, string path)
    {
        var headers = await RunAsync(environmentName, path);

        headers["Content-Security-Policy"].ToString().ShouldBe("default-src 'none'; frame-ancestors 'none'");
        headers["Referrer-Policy"].ToString().ShouldBe("no-referrer");
        headers.ContainsKey("Cross-Origin-Opener-Policy").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task InvokeAsync_ScalarInDevelopment_IsUnchangedByTheGooglePageRule()
    {
        var headers = await RunAsync("Development", "/scalar/v1");

        headers.ContainsKey("Content-Security-Policy").ShouldBeFalse();
        headers["Referrer-Policy"].ToString().ShouldBe("no-referrer");
        headers.ContainsKey("Cross-Origin-Opener-Policy").ShouldBeFalse();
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
