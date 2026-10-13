using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

public sealed class SecurityHeadersMiddlewareTests
{
    private const string ExpectedCsp =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; " +
        "frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    private const string ExpectedGoogleCsp =
        "default-src 'self'; script-src 'self' https://accounts.google.com/gsi/client; style-src 'self' https://accounts.google.com/gsi/style; " +
        "img-src 'self' data:; font-src 'self'; connect-src 'self' https://accounts.google.com/gsi/; frame-src https://accounts.google.com/gsi/; " +
        "object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    private static IOptions<GoogleOptions> Google(bool enabled) =>
        Options.Create(new GoogleOptions { Enabled = enabled, ClientId = enabled ? "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com" : null });

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private static async Task<DefaultHttpContext> RunAsync(string environment, bool https, RequestDelegate? endpoint = null, string path = "/", bool googleEnabled = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = https ? "https" : "http";
        context.Request.Path = path;
        var response = RecordingResponseFeature.Install(context);
        var middleware = new SecurityHeadersMiddleware(endpoint ?? (_ => Task.CompletedTask), Environment(environment), Google(googleEnabled));

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();

        return context;
    }

    private static Task WriteStatusAsync(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_Page_HasAllSecurityHeaders()
    {
        var context = await RunAsync("Development", https: true);

        var headers = context.Response.Headers;
        headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        headers.XFrameOptions.ToString().ShouldBe("DENY");
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin");
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        headers["Permissions-Policy"].ToString().ShouldBe("camera=(), microphone=(), geolocation=()");
        headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void DefaultCsp_BlocksInlineScriptAndStyleAndAllowsOnlyOwnSources()
    {
        CspProfiles.Default.ShouldBe(ExpectedCsp);
        CspProfiles.Default.ShouldNotContain("unsafe-inline");
        CspProfiles.Default.ShouldNotContain("unsafe-eval");
        CspProfiles.Default.ShouldNotContain("google");
        CspProfiles.Default.ShouldNotContain("*");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/account")]
    [InlineData("/")]
    public async Task InvokeAsync_EveryPath_GetsTheDefaultPolicy(string path)
    {
        var context = await RunAsync("Development", https: true, path: path);

        context.Response.Headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-6")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/LOGIN")]
    [InlineData("/Register")]
    public async Task InvokeAsync_GoogleEnabled_TheTwoButtonPagesGetTheGoogleProfile(string path)
    {
        var context = await RunAsync("Development", https: true, path: path, googleEnabled: true);

        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedGoogleCsp);
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin-allow-popups");
        headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        headers.XFrameOptions.ToString().ShouldBe("DENY");
        headers["Permissions-Policy"].ToString().ShouldBe("camera=(), microphone=(), geolocation=()");
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-6")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [InlineData("/")]
    [InlineData("/account")]
    [InlineData("/admin")]
    [InlineData("/access-denied")]
    [InlineData("/error")]
    [InlineData("/not-found")]
    [InlineData("/login/")]
    [InlineData("/login/x")]
    [InlineData("/register/")]
    [InlineData("/LOGIN/x")]
    [InlineData("/loginx")]
    [InlineData("/account/google")]
    [InlineData("/js/google-signin.js")]
    [InlineData("")]
    public async Task InvokeAsync_GoogleEnabled_EveryOtherPathKeepsTheDefaultProfile(string path)
    {
        var context = await RunAsync("Development", https: true, path: path, googleEnabled: true);

        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S9")]
    [InlineData("/login")]
    [InlineData("/register")]
    public async Task InvokeAsync_GoogleDisabled_NoPathGetsTheGoogleProfile(string path)
    {
        var context = await RunAsync("Development", https: true, path: path, googleEnabled: false);

        context.Response.Headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
        context.Response.Headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        context.Response.Headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin");
    }

    [Fact]
    [Trait("AC", "FEAT-004/BR-6")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public async Task InvokeAsync_GoogleEnabled_PathReExecutedAfterAnErrorGetsTheDefaultProfile()
    {
        var context = await RunAsync("Development", https: true, path: "/login", googleEnabled: true, endpoint: c =>
        {
            c.Request.Path = "/error";
            return WriteStatusAsync(c, 500);
        });

        context.Response.Headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
    }

    [Fact]
    [Trait("AC", "FEAT-004/BR-6")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void GoogleCsp_AddsOnlyTheGoogleSourcesAndStillBlocksInlineCode()
    {
        CspProfiles.Google.ShouldBe(ExpectedGoogleCsp);
        CspProfiles.Google.ShouldNotContain("unsafe-inline");
        CspProfiles.Google.ShouldNotContain("unsafe-eval");
        CspProfiles.Google.ShouldNotContain("*");
        CspProfiles.Google.ShouldNotContain("http:");
        CspProfiles.Google.ShouldNotContain("accounts.google.com ");
        CspProfiles.Google.Split(' ').Where(token => token.Contains("google", StringComparison.OrdinalIgnoreCase))
            .ShouldBe(["https://accounts.google.com/gsi/client;", "https://accounts.google.com/gsi/style;", "https://accounts.google.com/gsi/;", "https://accounts.google.com/gsi/;"]);
        CspProfiles.GooglePaths.OrderBy(path => path).ShouldBe(["/login", "/register"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_ErrorResponse_HasTheHeadersToo()
    {
        var context = await RunAsync("Development", https: true, endpoint: c => WriteStatusAsync(c, 500));

        context.Response.StatusCode.ShouldBe(500);
        context.Response.Headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
        context.Response.Headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_StaticAssetResponse_HasTheHeadersToo()
    {
        var context = await RunAsync("Development", https: true, endpoint: c =>
        {
            c.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            c.Response.ContentType = "text/javascript";
            return Task.CompletedTask;
        }, path: "/js/forms.js");

        context.Response.Headers.XFrameOptions.ToString().ShouldBe("DENY");
        context.Response.Headers.ContentSecurityPolicy.ToString().ShouldBe(ExpectedCsp);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_DevelopmentHttps_SendsNoHsts()
    {
        var context = await RunAsync("Development", https: true);

        context.Response.Headers.ContainsKey("Strict-Transport-Security").ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S7")]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task InvokeAsync_OutsideDevelopmentOverHttps_SendsHsts(string environment)
    {
        var context = await RunAsync(environment, https: true);

        context.Response.Headers["Strict-Transport-Security"].ToString().ShouldBe("max-age=31536000; includeSubDomains");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_OutsideDevelopmentOverHttp_SendsNoHsts()
    {
        var context = await RunAsync("Production", https: false);

        context.Response.Headers.ContainsKey("Strict-Transport-Security").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_NullContext_Throws()
    {
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask, Environment("Development"), Google(false));

        await Should.ThrowAsync<ArgumentNullException>(async () => await middleware.InvokeAsync(null!));
    }
}

public sealed class NoStoreMiddlewareTests
{
    private static async Task<DefaultHttpContext> RunAsync(RequestDelegate? endpoint = null)
    {
        var context = new DefaultHttpContext();
        var response = RecordingResponseFeature.Install(context);
        var middleware = new NoStoreMiddleware(endpoint ?? (_ => Task.CompletedTask));

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();

        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    [Trait("AC", "FEAT-004/US-8/S7")]
    public async Task InvokeAsync_PageOrBffResponse_IsNoStore()
    {
        var context = await RunAsync();

        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store, no-cache");
        context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public async Task InvokeAsync_ResponseThatChoseACachePolicy_IsLeftAlone()
    {
        var context = await RunAsync(c =>
        {
            c.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Task.CompletedTask;
        });

        context.Response.Headers.CacheControl.ToString().ShouldBe("public, max-age=31536000, immutable");
        context.Response.Headers.ContainsKey("Pragma").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public async Task InvokeAsync_RedirectResponse_IsNoStoreToo()
    {
        var context = await RunAsync(c =>
        {
            c.Response.Redirect("/login");
            return Task.CompletedTask;
        });

        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store, no-cache");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public async Task InvokeAsync_NullContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(async () => await new NoStoreMiddleware(_ => Task.CompletedTask).InvokeAsync(null!));
    }
}
