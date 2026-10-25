using AIAnimalFind.Web.Places;
using Microsoft.Extensions.Configuration;

namespace AIAnimalFind.Web.UnitTests.Configuration;

public sealed class MapOptionsTests
{
    private readonly MapOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Defaults_AreOnWithTheOpenStreetMapTilesAndVilnius_AndValid()
    {
        var options = new MapOptions();

        options.Enabled.ShouldBeTrue();
        options.TileUrlTemplate.ShouldBe("https://tile.openstreetmap.org/{z}/{x}/{y}.png");
        options.DefaultCenter.Latitude.ShouldBe(54.6872);
        options.DefaultCenter.Longitude.ShouldBe(25.2797);
        options.DefaultZoom.ShouldBe(12);
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("http://tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}.png")]
    [InlineData("https://tile.openstreetmap.org/{z}/{y}.png")]
    [InlineData("https://tile.openstreetmap.org/{x}/{y}.png")]
    [InlineData("https://user:pw@tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}/{y}.png?key=1")]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}/{y}.png#a")]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}/{y}.png{extra}")]
    [InlineData("https://tile.openstreetmap.org/ {z}/{x}/{y}.png")]
    [InlineData("https://127.0.0.1/{z}/{x}/{y}.png")]
    [InlineData("//tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("")]
    [InlineData(null)]
    public void Validate_BadTileTemplate_FailsNamingOnlyTheKey(string? template)
    {
        var result = _validator.Validate(null, new MapOptions { TileUrlTemplate = template });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldStartWith("Map:TileUrlTemplate ");
        result.Failures.Single().ShouldNotContain("openstreetmap");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Validate_ACustomHttpsTemplateWithALiteralHost_Succeeds()
    {
        _validator.Validate(null, new MapOptions { TileUrlTemplate = "https://tiles.example.org:8443/maps/{z}/{x}/{y}.png" }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}/{y}.png", "https://tile.openstreetmap.org")]
    [InlineData("https://tiles.example.org:8443/maps/{z}/{x}/{y}.png", "https://tiles.example.org:8443")]
    [InlineData("https://tiles.example.org:443/{z}/{x}/{y}.png", "https://tiles.example.org")]
    public void TileOrigin_IsSchemeHostAndPortOnly(string template, string expected)
    {
        MapOptions.TileOrigin(template).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData(null)]
    [InlineData("http://tile.openstreetmap.org/{z}/{x}/{y}.png")]
    [InlineData("https://{s}.tile.example.org/{z}/{x}/{y}.png")]
    public void TileOrigin_OfAnInvalidTemplate_IsNull(string? template)
    {
        MapOptions.TileOrigin(template).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData(90, 180, 18, true)]
    [InlineData(-90, -180, 1, true)]
    [InlineData(90.1, 0, 12, false)]
    [InlineData(-90.1, 0, 12, false)]
    [InlineData(0, 180.1, 12, false)]
    [InlineData(0, -180.1, 12, false)]
    [InlineData(double.NaN, 0, 12, false)]
    [InlineData(0, double.PositiveInfinity, 12, false)]
    [InlineData(0, 0, 0, false)]
    [InlineData(0, 0, 19, false)]
    public void Validate_CentreAndZoom_AreRangeChecked(double latitude, double longitude, int zoom, bool valid)
    {
        var options = new MapOptions { DefaultCenter = new MapCenter { Latitude = latitude, Longitude = longitude }, DefaultZoom = zoom };

        _validator.Validate(null, options).Succeeded.ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Validate_EachBadValue_NamesItsOwnKey()
    {
        var options = new MapOptions { DefaultCenter = new MapCenter { Latitude = 91, Longitude = 181 }, DefaultZoom = 99 };

        _validator.Validate(null, options).Failures!.ShouldBe(
        [
            "Map:DefaultCenter:Latitude must be between -90 and 90.",
            "Map:DefaultCenter:Longitude must be between -180 and 180.",
            "Map:DefaultZoom must be between 1 and 18.",
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Binding_TheShippedSettings_GivesTheDefaults_AndIsValid()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(TestSupport.SourceTree.WebProject, "appsettings.json"), optional: false)
            .Build();
        var options = new MapOptions();
        configuration.GetSection(MapOptions.SectionName).Bind(options);

        options.Enabled.ShouldBeTrue();
        options.TileUrlTemplate.ShouldBe(MapOptions.OpenStreetMapTiles);
        options.DefaultCenter.Latitude.ShouldBe(54.6872);
        options.DefaultZoom.ShouldBe(12);
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }
}
