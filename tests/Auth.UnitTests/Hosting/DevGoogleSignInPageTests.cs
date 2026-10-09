using System.Text.RegularExpressions;
using Auth.Api.Features;
using Auth.Api.Features.DevTools;
using Auth.Api.Hosting;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The Development-only Google sign-in test page: mapped only in Development with Google enabled, anonymous and hidden from
/// OpenAPI, served with the right content types, the client ID attribute-encoded, and a script that keeps nothing in the
/// browser. The page itself with real Google is a manual check (M20).
/// </summary>
public sealed class DevGoogleSignInPageTests
{
    private static WebApplication MapApp(string environment, bool googleEnabled, string clientId = TestGoogleTokens.ClientId)
    {
        var values = new Dictionary<string, string?>
        {
            ["Authentication:Google:Enabled"] = googleEnabled ? "true" : "false",
            ["Authentication:Google:ClientId"] = clientId,
        };
        var app = TestApp.Create(environment, services => services.AddAuthGoogle(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));
        app.MapAuthEndpoints();
        return app;
    }

    private static RouteEndpoint? Page(WebApplication app, string path = DevGoogleSignInPage.PagePath) =>
        TestApp.Endpoints(app).SingleOrDefault(endpoint => endpoint.RoutePattern.RawText == path);

    private static async Task<(DefaultHttpContext Context, string Body)> GetAsync(WebApplication app, string path)
    {
        var endpoint = Page(app, path).ShouldNotBeNull();
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(context);
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return (context, await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Development", true, true)]
    [InlineData("Development", false, false)]
    [InlineData("Production", true, false)]
    [InlineData("Staging", true, false)]
    [InlineData("Production", false, false)]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task Pages_AreMappedOnlyInDevelopmentWhenGoogleIsEnabled(string environment, bool googleEnabled, bool mapped)
    {
        await using var app = MapApp(environment, googleEnabled);

        (Page(app) is not null).ShouldBe(mapped);
        (Page(app, DevGoogleSignInPage.ScriptPath) is not null).ShouldBe(mapped);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task Pages_AreAnonymousByDesignAndHiddenFromTheOpenApiDocument()
    {
        await using var app = MapApp("Development", googleEnabled: true);

        foreach (var path in new[] { DevGoogleSignInPage.PagePath, DevGoogleSignInPage.ScriptPath })
        {
            var metadata = Page(app, path).ShouldNotBeNull().Metadata;
            metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
            metadata.GetOrderedMetadata<IAuthorizeData>().ShouldBeEmpty();
            metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
            metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
            metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["GET"]);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task Page_Served_IsHtmlWithTheClientIdInADataAttributeAndNoInlineScript()
    {
        await using var app = MapApp("Development", googleEnabled: true);

        var (context, body) = await GetAsync(app, DevGoogleSignInPage.PagePath);

        context.Response.ContentType.ShouldBe("text/html; charset=utf-8");
        context.Response.StatusCode.ShouldBe(200);
        body.ShouldContain($"data-client-id=\"{TestGoogleTokens.ClientId}\"");
        body.ShouldNotContain("{{ClientId}}");
        body.ShouldContain("Send the same request again");
        body.ShouldContain("<script src=\"/dev/google-signin.js\"></script>");
        body.ShouldContain("<script src=\"https://accounts.google.com/gsi/client\" async defer></script>");

        // Every script element has a src: there is no inline code, so the policy needs no 'unsafe-inline'.
        Regex.Matches(body, "<script(?<attributes>[^>]*)>").ShouldAllBe(match => match.Groups["attributes"].Value.Contains("src=", StringComparison.Ordinal));
        body.ShouldNotContain("style=");
        body.ShouldNotContain("onclick");
        body.ShouldNotContain("javascript:");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task Page_Served_SendsNoStoreHeaders()
    {
        await using var app = MapApp("Development", googleEnabled: true);
        var endpoint = Page(app).ShouldNotBeNull();

        endpoint.Metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
    }

    [Theory]
    [InlineData("\"><script>alert(1)</script>")]
    [InlineData("a\" onfocus=\"alert(1)")]
    [InlineData("'&<>")]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void RenderPage_ClientIdWithMarkup_IsHtmlAttributeEncodedAndCannotBreakOutOfTheAttribute(string hostile)
    {
        // The options validator rejects such a value at start-up; the encoding is the second line of defence.
        var body = DevGoogleSignInPage.RenderPage(hostile);

        body.ShouldNotContain(hostile);
        var attribute = Regex.Match(body, "data-client-id=\"(?<value>[^\"]*)\"");
        attribute.Success.ShouldBeTrue();
        attribute.Groups["value"].Value.ShouldNotContain("<");
        attribute.Groups["value"].Value.ShouldNotContain(">");
        Regex.Count(body, "<script").ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void RenderPage_MissingClientId_RendersAnEmptyAttributeNeverTheWordNull()
    {
        var html = DevGoogleSignInPage.RenderPage(null);

        html.ShouldContain("data-client-id=\"\"");
        html.ShouldNotContain("null");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public async Task Script_Served_IsJavaScriptThatPostsToTheGoogleEndpointAndBuildsTheNonceInTheBrowser()
    {
        await using var app = MapApp("Development", googleEnabled: true);

        var (context, body) = await GetAsync(app, DevGoogleSignInPage.ScriptPath);

        context.Response.ContentType.ShouldBe("text/javascript; charset=utf-8");
        body.ShouldContain("/api/auth/google");
        body.ShouldContain("new Uint8Array(32)", Case.Sensitive, "the verifier is 32 random bytes");
        body.ShouldContain("crypto.getRandomValues(raw)");
        body.ShouldContain("crypto.subtle.digest('SHA-256'");
        body.ShouldContain("nonceVerifier");
        body.ShouldContain("idToken");
        body.ShouldContain("onGoogleLibraryLoad");
        body.ShouldContain("repeatButton");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void Script_KeepsNothingInTheBrowserAndPutsNothingInTheUrl()
    {
        var script = DevGoogleSignInPage.Script;

        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "indexedDB", "location.search", "location.hash", "location.href", "history.", "innerHTML", "eval(", "new Function", "document.write", "console.log" })
        {
            script.ShouldNotContain(forbidden, Case.Sensitive, forbidden);
        }

        script.ShouldContain("credentials: 'omit'");
        script.ShouldContain("textContent");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void Script_NoncePairIsRenewedAfterEverySignInBecauseAProofIsSingleUse()
    {
        var script = DevGoogleSignInPage.Script;

        script.ShouldContain("await initialize();");
        script.ShouldContain("finally");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void Template_ContainsNoRealClientIdOrSecret()
    {
        var template = DevGoogleSignInPage.Template + DevGoogleSignInPage.Script;

        template.ShouldNotContain("apps.googleusercontent.com");
        template.ShouldNotContain("client_secret", Case.Insensitive);
        template.ShouldContain(DevGoogleSignInPage.ClientIdPlaceholder);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S5")]
    public void IsDevPagePath_OnlyTheTwoExactPaths()
    {
        DevGoogleSignInPage.IsDevPagePath("/dev/google-signin").ShouldBeTrue();
        DevGoogleSignInPage.IsDevPagePath("/dev/google-signin.js").ShouldBeTrue();
        DevGoogleSignInPage.IsDevPagePath("/DEV/GOOGLE-SIGNIN").ShouldBeTrue();
        DevGoogleSignInPage.IsDevPagePath("/dev/google-signin/").ShouldBeFalse();
        DevGoogleSignInPage.IsDevPagePath("/dev/google-signin2").ShouldBeFalse();
        DevGoogleSignInPage.IsDevPagePath("/api/auth/google").ShouldBeFalse();
    }
}
