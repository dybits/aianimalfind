using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The upload gate (30 MB for a signed-in POST to /listings/new only) and the Location profile (exact path only).</summary>
public sealed class UploadGateAndLocationProfileTests
{
    private sealed class BodyLimit : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly { get; set; }

        public long? MaxRequestBodySize { get; set; } = 32 * 1024;
    }

    private static DefaultHttpContext Context(string method, string path, bool signedIn, long? length = null, bool readOnlyLimit = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.ContentLength = length;
        context.Response.Body = new MemoryStream();
        if (signedIn)
        {
            context.User = WebTestContext.User();
        }

        context.Features.Set<IHttpMaxRequestBodySizeFeature>(new BodyLimit { IsReadOnly = readOnlyLimit });
        return context;
    }

    private static async Task<(bool Reached, DefaultHttpContext Context)> RunGateAsync(DefaultHttpContext context)
    {
        var reached = false;
        await new UploadBodySizeMiddleware(_ => { reached = true; return Task.CompletedTask; }).InvokeAsync(context);
        return (reached, context);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Gate_SignedInPostToTheFormPage_GetsThirtyMegabytesAndBoundedFormOptions()
    {
        var (reached, context) = await RunGateAsync(Context("POST", "/listings/new", signedIn: true, length: 1000));

        reached.ShouldBeTrue();
        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(30L * 1024 * 1024);
        context.Features.Get<IFormFeature>().ShouldBeOfType<FormFeature>();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData("POST", "/listings/new", false)]
    public async Task Gate_AnAnonymousPost_NeverGetsTheLargeLimit(string method, string path, bool signedIn)
    {
        var (_, context) = await RunGateAsync(Context(method, path, signedIn));

        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S3")]
    [InlineData("GET", "/listings/new", true)]
    [InlineData("POST", "/listings/new", false)]
    [InlineData("POST", "/listings/new/", true)]
    [InlineData("POST", "/listings/newx", true)]
    [InlineData("POST", "/listings/new/extra", true)]
    [InlineData("POST", "/login", true)]
    [InlineData("POST", "/", true)]
    public async Task Gate_AnythingElse_KeepsTheDefaultLimit(string method, string path, bool signedIn)
    {
        var (reached, context) = await RunGateAsync(Context(method, path, signedIn));

        reached.ShouldBeTrue();
        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
    }

    [Fact]
    public async Task Gate_PathAnyLetterCase_StillMatchesTheExactPath()
    {
        var (_, context) = await RunGateAsync(Context("POST", "/Listings/NEW", signedIn: true));

        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(30L * 1024 * 1024);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Gate_AnnouncedMoreThanThirtyMegabytes_Is413WithoutReadingTheBody()
    {
        var (reached, context) = await RunGateAsync(Context("POST", "/listings/new", signedIn: true, length: (30L * 1024 * 1024) + 1));

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(413);
    }

    [Fact]
    public async Task Gate_ExactlyThirtyMegabytes_IsLetThrough()
    {
        var (reached, _) = await RunGateAsync(Context("POST", "/listings/new", signedIn: true, length: 30L * 1024 * 1024));

        reached.ShouldBeTrue();
    }

    [Fact]
    public async Task Gate_AReadOnlyLimit_IsLeftAlone()
    {
        var (reached, context) = await RunGateAsync(Context("POST", "/listings/new", signedIn: true, readOnlyLimit: true));

        reached.ShouldBeTrue();
        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
    }

    [Fact]
    public async Task Gate_NoLimitFeature_StillPassesOn()
    {
        var context = Context("POST", "/listings/new", signedIn: true);
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(null);

        var (reached, _) = await RunGateAsync(context);

        reached.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Gate_FormOptions_LimitEachSectionToAPhotoPlusSlackNotTheWholeBody()
    {
        var (_, context) = await RunGateAsync(Context("POST", "/listings/new", signedIn: true, length: 1000));

        var form = context.Features.Get<IFormFeature>().ShouldBeOfType<FormFeature>();
        form.ShouldNotBeNull();
        UploadBodySizeMiddleware.SectionLimitBytes.ShouldBe(7L * 1024 * 1024);
        UploadBodySizeMiddleware.SectionLimitBytes.ShouldBeLessThan(UploadBodySizeMiddleware.MaxBodyBytes);
        UploadBodySizeMiddleware.SectionLimitBytes.ShouldBeGreaterThan(ListingInputValidator.MaxPhotoBytes);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Gate_ASectionOverTheLimit_IsTheSame413PageNotAServerError()
    {
        var context = Context("POST", "/listings/new", signedIn: true, length: 1000);

        await new UploadBodySizeMiddleware(_ => throw new InvalidDataException("Multipart body length limit exceeded.")).InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(413);
    }

    private const string EditPath = "/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit";

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Gate_SignedInPostToTheEditPage_GetsThirtyMegabytes_AnonymousAndLookAlikesDoNot()
    {
        var (_, edit) = await RunGateAsync(Context("POST", EditPath, signedIn: true, length: 1000));
        var (_, anonymous) = await RunGateAsync(Context("POST", EditPath, signedIn: false));
        var (_, lookAlike) = await RunGateAsync(Context("POST", EditPath + "/", signedIn: true));
        var (_, closePage) = await RunGateAsync(Context("POST", EditPath.Replace("/edit", "/close", StringComparison.Ordinal), signedIn: true));

        edit.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(30L * 1024 * 1024);
        anonymous.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
        lookAlike.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
        closePage.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Gate_EditPageAnnouncingMoreThanThirtyMegabytes_Is413()
    {
        var (reached, context) = await RunGateAsync(Context("POST", EditPath, signedIn: true, length: (30L * 1024 * 1024) + 1));

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(413);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Location_EditPage_GetsTheLocationProfileAndItsLookAlikesDoNot()
    {
        var edit = await HeadersAsync(EditPath);
        var close = await HeadersAsync(EditPath.Replace("/edit", "/close", StringComparison.Ordinal));
        var trailing = await HeadersAsync(EditPath + "/");

        edit.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.LocationWithTiles(OsmOrigin));
        edit["Permissions-Policy"].ToString().ShouldBe(CspProfiles.LocationPermissionsPolicy);
        close.ContentSecurityPolicy.ToString().ShouldNotContain("blob:");
        trailing.ContentSecurityPolicy.ToString().ShouldNotContain("blob:");
        close["Permissions-Policy"].ToString().ShouldContain("geolocation=()");
    }

    [Fact]
    public async Task Gate_NullContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => new UploadBodySizeMiddleware(_ => Task.CompletedTask).InvokeAsync(null!));
    }

    private const string OsmOrigin = "https://tile.openstreetmap.org";

    private static async Task<IHeaderDictionary> HeadersAsync(string path, bool google = false)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        var options = Options.Create(new GoogleOptions { Enabled = google, ClientId = google ? "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com" : null });
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = path;
        var response = RecordingResponseFeature.Install(context);
        await new SecurityHeadersMiddleware(_ => Task.CompletedTask, environment.Object, options).InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context.Response.Headers;
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Location_FormPage_GetsExactlyTheLocationProfile()
    {
        var headers = await HeadersAsync("/listings/new");

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.LocationWithTiles(OsmOrigin));
        headers.ContentSecurityPolicy.ToString().ShouldContain("img-src 'self' data: blob: https://tile.openstreetmap.org;");
        CspProfiles.Location.ShouldContain("img-src 'self' data: blob:");
        CspProfiles.Location.ShouldNotContain("unsafe");
        CspProfiles.Location.ShouldContain("script-src 'self';");
        headers["Permissions-Policy"].ToString().ShouldBe("camera=(), microphone=(), geolocation=(self)");
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [InlineData("/listings/new/")]
    [InlineData("/listings/newx")]
    [InlineData("/listings/new/sub")]
    [InlineData("/listings/")]
    [InlineData("/listingsx")]
    [InlineData("/listings/search")]
    [InlineData("/")]
    [InlineData("/login")]
    public async Task Location_AnyOtherPath_KeepsTheDefaultProfile(string path)
    {
        var headers = await HeadersAsync(path);

        headers.ContentSecurityPolicy.ToString().ShouldNotContain("blob:");
        headers["Permissions-Policy"].ToString().ShouldNotContain("geolocation=(self)");
        headers["Permissions-Policy"].ToString().ShouldContain("geolocation=()");
    }

    [Fact]
    public async Task Location_GooglePages_AreUnchanged()
    {
        var headers = await HeadersAsync("/login", google: true);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Google);
        headers.ContentSecurityPolicy.ToString().ShouldNotContain("blob:");
    }

    [Fact]
    public void ListingPaths_NoPath_IsNeitherUploadNorLocation()
    {
        ListingPaths.IsUploadPath(default).ShouldBeFalse();
        ListingPaths.UsesLocationProfile(default).ShouldBeFalse();
        ListingPaths.IsUploadPath("/listings/new").ShouldBeTrue();
        ListingPaths.UsesLocationProfile("/LISTINGS/new").ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S1")]
    [InlineData("/listings")]
    [InlineData("/LISTINGS")]
    public async Task Location_SearchPage_GetsExactlyTheLocationProfile(string path)
    {
        var headers = await HeadersAsync(path);

        // The search page renders the map (FEAT-008 US-3): the Location profile plus the tile origin, and the origin-only referrer policy.
        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.LocationWithTiles("https://tile.openstreetmap.org"));
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Permissions-Policy"].ToString().ShouldBe("camera=(), microphone=(), geolocation=(self)");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void ListingPaths_SearchPage_IsLocationButNeverAnUploadPath()
    {
        ListingPaths.UsesLocationProfile("/listings").ShouldBeTrue();
        ListingPaths.UsesLocationProfile("/listings/").ShouldBeFalse();
        ListingPaths.UsesLocationProfile("/listingsx").ShouldBeFalse();
        ListingPaths.UsesLocationProfile("/listings/search").ShouldBeFalse();
        ListingPaths.IsUploadPath("/listings").ShouldBeFalse();
    }
}
