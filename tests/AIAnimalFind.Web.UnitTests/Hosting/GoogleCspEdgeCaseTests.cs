using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>QA edge cases for the CSP profile choice (BR-6, BR-10): look-alike paths, path base, assets, and a directive-by-directive check of the Google policy.</summary>
public sealed class GoogleCspEdgeCaseTests
{
    private static async Task<IHeaderDictionary> HeadersAsync(string path, bool googleEnabled = true, string? pathBase = null, int status = 200)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = path;
        if (pathBase is not null)
        {
            context.Request.PathBase = pathBase;
        }

        var response = RecordingResponseFeature.Install(context);
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Development");
        var google = Options.Create(new GoogleOptions { Enabled = googleEnabled, ClientId = googleEnabled ? "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com" : null });
        var middleware = new SecurityHeadersMiddleware(c => { c.Response.StatusCode = status; return Task.CompletedTask; }, environment.Object, google);

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context.Response.Headers;
    }

    private static Dictionary<string, string[]> Directives(string policy) =>
        policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(parts => parts[0], parts => parts[1..], StringComparer.Ordinal);

    [Theory]
    [Trait("AC", "FEAT-004/BR-6")]
    [InlineData("/login/")]
    [InlineData("/login//")]
    [InlineData("//login")]
    [InlineData("/login.")]
    [InlineData("/login;x=1")]
    [InlineData("/login%2F")]
    [InlineData("/ login")]
    [InlineData("/registers")]
    [InlineData("/register/x")]
    [InlineData("/Logins")]
    [InlineData("/account/login")]
    [InlineData("/js/google-signin.js")]
    [InlineData("/account/google")]
    [InlineData("")]
    [InlineData("/")]
    public async Task Headers_LookAlikePathsAndAssets_KeepTheDefaultProfileEvenWithGoogleOn(string path)
    {
        var headers = await HeadersAsync(path);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Default, path);
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin", path);
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin", path);
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-6")]
    [InlineData("/login", null)]
    [InlineData("/register", null)]
    [InlineData("/LOGIN", null)]
    [InlineData("/Register", null)]
    [InlineData("/login", "/app")]
    public async Task Headers_TheTwoButtonPages_GetTheGoogleProfileAndTheMatchingPolicies_AlsoBehindAPathBase(string path, string? pathBase)
    {
        var headers = await HeadersAsync(path, pathBase: pathBase);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Google);
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin-allow-popups");
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-6")]
    [InlineData(302)]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task Headers_AnyStatusOnAButtonPage_StillCarriesTheNonNegotiableHeaders(int status)
    {
        var headers = await HeadersAsync("/login", status: status);

        headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        headers.XFrameOptions.ToString().ShouldBe("DENY");
        Directives(headers.ContentSecurityPolicy.ToString())["frame-ancestors"].ShouldBe(["'none'"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/BR-6")]
    public void GoogleProfile_DiffersFromTheDefaultOnlyByTheDocumentedGoogleSources()
    {
        var google = Directives(CspProfiles.Google);
        var standard = Directives(CspProfiles.Default);

        google.Keys.OrderBy(k => k, StringComparer.Ordinal).ShouldBe(standard.Keys.OrderBy(k => k, StringComparer.Ordinal));
        var changed = google.Keys.Where(k => !google[k].SequenceEqual(standard[k])).OrderBy(k => k, StringComparer.Ordinal).ToList();
        changed.ShouldBe(["connect-src", "frame-src", "script-src", "style-src"]);

        google["script-src"].ShouldBe(["'self'", "https://accounts.google.com/gsi/client"]);
        google["style-src"].ShouldBe(["'self'", "https://accounts.google.com/gsi/style"]);
        google["connect-src"].ShouldBe(["'self'", "https://accounts.google.com/gsi/"]);
        google["frame-src"].ShouldBe(["https://accounts.google.com/gsi/"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/BR-6")]
    public void GoogleProfile_HasNoWildcardNoUnsafeKeywordNoHttpSourceAndOnlyOneForeignHost()
    {
        var sources = Directives(CspProfiles.Google).SelectMany(d => d.Value).ToList();

        sources.ShouldNotContain("*");
        sources.ShouldNotContain("'unsafe-inline'");
        sources.ShouldNotContain("'unsafe-eval'");
        sources.ShouldNotContain("'unsafe-hashes'");
        sources.ShouldNotContain("'strict-dynamic'");
        sources.Count(s => s == "data:").ShouldBe(1, "data: is allowed for images only");
        sources.Where(s => s.StartsWith("http", StringComparison.Ordinal)).ShouldAllBe(s => s.StartsWith("https://accounts.google.com/gsi/", StringComparison.Ordinal));
        Directives(CspProfiles.Google)["img-src"].ShouldBe(["'self'", "data:"]);
        Directives(CspProfiles.Google)["object-src"].ShouldBe(["'none'"]);
        Directives(CspProfiles.Google)["base-uri"].ShouldBe(["'none'"]);
        Directives(CspProfiles.Google)["form-action"].ShouldBe(["'self'"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/BR-6")]
    public void GooglePaths_AreExactlyTheTwoButtonPages_AndNoPathOfAnotherFeature()
    {
        CspProfiles.GooglePaths.OrderBy(p => p, StringComparer.Ordinal).ShouldBe(["/login", "/register"]);
        CspProfiles.UsesGoogleProfile(default).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/BR-6")]
    public async Task Headers_GoogleOff_NoPathEverGetsAGoogleSourceNotEvenTheButtonPages()
    {
        foreach (var path in new[] { "/login", "/register", "/LOGIN" })
        {
            var headers = await HeadersAsync(path, googleEnabled: false);

            headers.ContentSecurityPolicy.ToString().ShouldNotContain("google");
            headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin");
        }
    }
}
