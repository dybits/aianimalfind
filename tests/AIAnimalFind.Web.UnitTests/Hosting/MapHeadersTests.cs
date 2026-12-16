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

    private static async Task<IHeaderDictionary> HeadersAsync(string path, MapOptions? map = null, bool googleEnabled = false, int status = 200, string method = "GET")
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        var google = Options.Create(new GoogleOptions { Enabled = googleEnabled, ClientId = googleEnabled ? "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com" : null });
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = path;
        context.Request.Method = method;
        var response = RecordingResponseFeature.Install(context);
        context.Response.StatusCode = status;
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
    [InlineData("/listings")]
    [InlineData("/LISTINGS")]
    public async Task PickerPages_GetTheTileOriginInImgSrcAndTheOriginOnlyReferrerPolicy(string path)
    {
        var headers = await HeadersAsync(path);

        Directives(headers.ContentSecurityPolicy.ToString())["img-src"].ShouldBe(["'self'", "data:", "blob:", Osm]);
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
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
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/close")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f1")]
    [InlineData("/listings/not-a-guid")]
    [InlineData("/listings/{5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10}")]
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

    private const string DetailsPath = "/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10";

    [Theory]
    [Trait("AC", "FEAT-035/US-2")]
    [InlineData(DetailsPath, "GET")]
    [InlineData("/LISTINGS/5F0C2B7E-3A41-4D6F-9C1E-2B8A7D4E6F10", "GET")]
    [InlineData(DetailsPath, "HEAD")]
    [InlineData(DetailsPath, "POST")]
    public async Task TheListingPage_Answering200_GetsTheDefaultProfilePlusTheTileOrigin_AndNothingElse(string path, string method)
    {
        var headers = await HeadersAsync(path, method: method);

        var csp = headers.ContentSecurityPolicy.ToString();
        csp.ShouldBe(CspProfiles.DefaultWithTiles(Osm));
        var details = Directives(csp);
        var plain = Directives(CspProfiles.Default);
        details.Keys.ShouldBe(plain.Keys);
        foreach (var directive in plain.Keys.Where(k => k != "img-src"))
        {
            details[directive].ShouldBe(plain[directive], directive);
        }

        details["img-src"].ShouldBe(["'self'", "data:", Osm]);
        csp.ShouldNotContain("blob:");
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["Permissions-Policy"].ToString().ShouldBe(SecurityHeadersMiddleware.PermissionsPolicy);
        headers["Cross-Origin-Opener-Policy"].ToString().ShouldBe("same-origin");
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-2")]
    [InlineData(404)]
    [InlineData(410)]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(302)]
    [InlineData(500)]
    public async Task TheListingPage_AnsweringAnythingButOk_KeepsTheDefaultProfile(int status)
    {
        var headers = await HeadersAsync(DetailsPath, status: status);

        headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Default);
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public async Task TheListingPage_WithTheMapSwitchedOffOrAnInvalidTemplate_KeepsTheDefaultProfile()
    {
        foreach (var map in new[] { new MapOptions { Enabled = false }, new MapOptions { TileUrlTemplate = "http://evil.example/{z}/{x}/{y}.png" } })
        {
            var headers = await HeadersAsync(DetailsPath, map);

            headers.ContentSecurityPolicy.ToString().ShouldBe(CspProfiles.Default);
            headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public async Task TheListingPage_WithACustomTemplate_AllowsOnlyThatOrigin()
    {
        var csp = (await HeadersAsync(DetailsPath, new MapOptions { TileUrlTemplate = "https://tiles.example.org:8443/maps/{z}/{x}/{y}.png" })).ContentSecurityPolicy.ToString();

        Directives(csp)["img-src"].ShouldBe(["'self'", "data:", "https://tiles.example.org:8443"]);
        csp.ShouldNotContain("openstreetmap");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void DefaultWithTiles_AddsTheOriginOnce_AndWithoutOneIsTheDefaultProfile()
    {
        CspProfiles.DefaultWithTiles(null).ShouldBe(CspProfiles.Default);
        CspProfiles.DefaultWithTiles(string.Empty).ShouldBe(CspProfiles.Default);
        CspProfiles.DefaultWithTiles(Osm).Split("openstreetmap").Length.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void IsDetails_IsTheExactGuidPathOnly()
    {
        ListingPaths.IsDetails(DetailsPath).ShouldBeTrue();
        ListingPaths.IsDetails(DetailsPath.ToUpperInvariant()).ShouldBeTrue();
        ListingPaths.IsDetails(DetailsPath + "/").ShouldBeFalse();
        ListingPaths.IsDetails(DetailsPath + "/edit").ShouldBeFalse();
        ListingPaths.IsDetails(DetailsPath + "/close").ShouldBeFalse();
        ListingPaths.IsDetails("/listings/new").ShouldBeFalse();
        ListingPaths.IsDetails("/listings/abc").ShouldBeFalse();
        ListingPaths.IsDetails("/x" + DetailsPath).ShouldBeFalse();
        ListingPaths.IsDetails(default).ShouldBeFalse();

        // SEC-035-01: a trailing line feed (a request for ".../guid%0A") is not the page of a listing, and not its edit page either.
        ListingPaths.IsDetails(DetailsPath + "\n").ShouldBeFalse();
        ListingPaths.UsesMap(DetailsPath + "\n").ShouldBeFalse();
        ListingPaths.UsesLocationProfile(DetailsPath + "/edit\n").ShouldBeFalse();
        ListingPaths.IsUploadPath(DetailsPath + "/edit\n").ShouldBeFalse();
        ListingPaths.UsesLocationProfile(DetailsPath).ShouldBeFalse();
        ListingPaths.IsUploadPath(DetailsPath).ShouldBeFalse();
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
    public void UsesMap_IsThePublishEditSearchAndListingPagesOnly()
    {
        ListingPaths.UsesMap(DetailsPath).ShouldBeTrue();
        ListingPaths.UsesMap(DetailsPath + "/close").ShouldBeFalse();
        ListingPaths.UsesMap("/listings/new").ShouldBeTrue();
        ListingPaths.UsesMap("/LISTINGS/New").ShouldBeTrue();
        ListingPaths.UsesMap(EditPath).ShouldBeTrue();
        ListingPaths.UsesMap("/listings").ShouldBeTrue();
        ListingPaths.UsesMap("/LISTINGS").ShouldBeTrue();
        ListingPaths.UsesMap("/listings/").ShouldBeFalse();
        ListingPaths.UsesMap("/listings/search").ShouldBeFalse();
        ListingPaths.UsesMap("/listings/new/").ShouldBeFalse();
        ListingPaths.UsesMap(EditPath + "/").ShouldBeFalse();
        ListingPaths.UsesMap("/listings/not-a-guid/edit").ShouldBeFalse();
        ListingPaths.UsesMap("/login").ShouldBeFalse();
        ListingPaths.UsesMap(default).ShouldBeFalse();
    }
}

/// <summary>FEAT-035: what the script of the read-only map of the listing page may do (static checks of the shipped file; the behaviour in a browser is a manual check).</summary>
public sealed class ListingMapScriptTests
{
    private static string Script() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "listing-map.js"));

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void TheMap_HasAViewBeforeTheCircleIsMeasured()
    {
        // Found in the first real run: Leaflet throws in Circle.getBounds() on a map without a centre, and the map stayed hidden.
        var script = Script();

        var centre = script.IndexOf("center: centre", StringComparison.Ordinal);
        centre.ShouldBeGreaterThan(0);
        script.IndexOf("circle.getBounds()", StringComparison.Ordinal).ShouldBeGreaterThan(centre);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void Script_ReadsOnlyTheFourPublicAttributes_AndNeverUsesTheNetworkStorageOrHtml()
    {
        var script = Script();

        foreach (var attribute in new[] { "dataset.latitude", "dataset.longitude", "dataset.radiusMetres", "dataset.tileUrl" })
        {
            script.ShouldContain(attribute);
        }

        foreach (var forbidden in new[] { "fetch(", "XMLHttpRequest", "sendBeacon", "localStorage", "sessionStorage", "document.cookie", "innerHTML", "insertAdjacentHTML", "eval(", "geolocation", "marker(", "L.marker" })
        {
            script.ShouldNotContain(forbidden, Case.Sensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void Script_StartsLazily_FitsTheCircleWithMaxZoom16_AndDoesNotZoomWithTheWheel()
    {
        var script = Script();

        script.ShouldContain("IntersectionObserver");
        script.ShouldContain("ResizeObserver");
        script.ShouldContain("const maxZoom = 16;");
        script.ShouldContain("scrollWheelZoom: false");
        script.ShouldContain("dragging: !coarsePointer");
        script.ShouldContain("interactive: false");
        script.ShouldContain("dashArray");
        script.ShouldContain("startsWith('https://')");
    }
}
