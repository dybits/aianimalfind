using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The headers of the pages with the map (ADR-0019): the tile origin in <c>img-src</c> and the referrer policy, on those pages only.</summary>
public sealed class MapHeadersTests
{
    private const string EditPath = "/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit";
    private const string Osm = "https://tile.openstreetmap.org";

    private static async Task<IHeaderDictionary> HeadersAsync(string path, MapOptions? map = null, bool googleEnabled = false)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        var google = Options.Create(new GoogleOptions { Enabled = googleEnabled, ClientId = googleEnabled ? "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com" : null });
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = path;
        var response = RecordingResponseFeature.Install(context);
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask, environment.Object, google, map is null ? null : Options.Create(map));

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context.Response.Headers;
    }

    private static Dictionary<string, string[]> Directives(string policy) =>
        policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(parts => parts[0], parts => parts[1..], StringComparer.Ordinal);

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("/listings/new")]
    [InlineData("/LISTINGS/NEW")]
    [InlineData(EditPath)]
    public async Task PickerPages_GetTheTileOriginInImgSrcAndTheOriginOnlyReferrerPolicy(string path)
    {
        var headers = await HeadersAsync(path);

        Directives(headers.ContentSecurityPolicy.ToString())["img-src"].ShouldBe(["'self'", "data:", "blob:", Osm]);
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Permissions-Policy"].ToString().ShouldBe("camera=(), microphone=(), geolocation=(self)");
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("/listings")]
    [InlineData("/LISTINGS")]
    public async Task TheSearchPage_HasNoMapYet_SoNoTileOriginAndNoReferrerRelaxation(string path)
    {
        var headers = await HeadersAsync(path);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Location);
        headers.ContentSecurityPolicy.ToString().ShouldNotContain("openstreetmap");
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        headers["Permissions-Policy"].ToString().ShouldBe("camera=(), microphone=(), geolocation=(self)");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task PickerPages_ChangeNothingButImgSrc_NoNewScriptStyleOrConnectOrigin()
    {
        var picker = Directives((await HeadersAsync("/listings/new")).ContentSecurityPolicy.ToString());
        var location = Directives(CspProfiles.Location);

        picker.Keys.ShouldBe(location.Keys);
        foreach (var directive in location.Keys.Where(k => k != "img-src"))
        {
            picker[directive].ShouldBe(location[directive], directive);
        }

        picker["script-src"].ShouldBe(["'self'"]);
        picker["style-src"].ShouldBe(["'self'"]);
        picker["connect-src"].ShouldBe(["'self'"]);
        picker["frame-src"].ShouldBe(["'none'"]);
        (await HeadersAsync("/listings/new")).ContentSecurityPolicy.ToString().ShouldNotContain("unsafe");
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/close")]
    [InlineData("/listings/new/")]
    [InlineData("/places/search")]
    [InlineData("/my/listings")]
    public async Task OtherPages_KeepTheDefaultProfileAndTheSameOriginReferrerPolicy(string path)
    {
        var headers = await HeadersAsync(path);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Default);
        headers.ContentSecurityPolicy.ToString().ShouldNotContain("openstreetmap");
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        headers["Permissions-Policy"].ToString().ShouldBe(SecurityHeadersMiddleware.PermissionsPolicy);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task AGoogleLoginPage_IsUnchanged()
    {
        var headers = await HeadersAsync("/login", googleEnabled: true);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Google);
        headers["Referrer-Policy"].ToString().ShouldBe(CspProfiles.GoogleReferrerPolicy);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task ACustomTileTemplate_ChangesTheOrigin_AndOnlyThatOriginIsAllowed()
    {
        var map = new MapOptions { TileUrlTemplate = "https://tiles.example.org:8443/maps/{z}/{x}/{y}.png" };

        var csp = (await HeadersAsync("/listings/new", map)).ContentSecurityPolicy.ToString();

        Directives(csp)["img-src"].ShouldBe(["'self'", "data:", "blob:", "https://tiles.example.org:8443"]);
        csp.ShouldNotContain("openstreetmap");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task WithTheMapSwitchedOff_NoTileOriginIsAllowed_AndTheReferrerPolicyStaysSameOrigin()
    {
        var headers = await HeadersAsync("/listings/new", new MapOptions { Enabled = false });

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Location);
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task AnInvalidTemplate_NeverReachesTheHeader()
    {
        var headers = await HeadersAsync("/listings/new", new MapOptions { TileUrlTemplate = "http://evil.example/{z}/{x}/{y}.png" });

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Location);
        headers.ContentSecurityPolicy.ToString().ShouldNotContain("evil");
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void LocationWithTiles_AddsTheOriginOnce_AndWithoutOneIsTheLocationProfile()
    {
        CspProfiles.LocationWithTiles(null).ShouldBe(CspProfiles.Location);
        CspProfiles.LocationWithTiles(string.Empty).ShouldBe(CspProfiles.Location);
        CspProfiles.LocationWithTiles(Osm).ShouldContain("img-src 'self' data: blob: https://tile.openstreetmap.org;");
        CspProfiles.LocationWithTiles(Osm).Split("openstreetmap").Length.ShouldBe(2);
        CspProfiles.LocationReferrerPolicy.ShouldBe("strict-origin-when-cross-origin");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void UsesMap_IsThePublishAndEditPagesOnly()
    {
        ListingPaths.UsesMap("/listings/new").ShouldBeTrue();
        ListingPaths.UsesMap("/LISTINGS/New").ShouldBeTrue();
        ListingPaths.UsesMap(EditPath).ShouldBeTrue();
        ListingPaths.UsesMap("/listings").ShouldBeFalse();
        ListingPaths.UsesMap("/listings/new/").ShouldBeFalse();
        ListingPaths.UsesMap(EditPath + "/").ShouldBeFalse();
        ListingPaths.UsesMap("/listings/not-a-guid/edit").ShouldBeFalse();
        ListingPaths.UsesMap("/login").ShouldBeFalse();
        ListingPaths.UsesMap(default).ShouldBeFalse();
    }
}
