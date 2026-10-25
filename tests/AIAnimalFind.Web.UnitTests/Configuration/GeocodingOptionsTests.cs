using AIAnimalFind.Web.Places;
using Microsoft.Extensions.Configuration;

namespace AIAnimalFind.Web.UnitTests.Configuration;

public sealed class GeocodingOptionsTests
{
    private readonly GeocodingOptionsValidator _validator = new();

    private static GeocodingOptions Enabled(string? contact = "mailto:project@example.org") => new() { Enabled = true, Contact = contact };

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Defaults_AreOffAndValid_WithThePolicyLimits()
    {
        var options = new GeocodingOptions();

        options.Enabled.ShouldBeFalse();
        options.MinInterval.ShouldBe(TimeSpan.FromSeconds(1));
        options.Timeout.ShouldBe(TimeSpan.FromSeconds(5));
        options.PerCallerLimit.ShouldBe(20);
        options.PerCallerWindow.ShouldBe(TimeSpan.FromMinutes(1));
        options.CacheDuration.ShouldBe(TimeSpan.FromHours(24));
        options.EmptyCacheDuration.ShouldBe(TimeSpan.FromHours(1));
        options.CacheMaxEntries.ShouldBe(2000);
        options.BackOff.ShouldBe(TimeSpan.FromMinutes(5));
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Validate_EnabledWithAMailtoOrHttpsContact_Succeeds()
    {
        _validator.Validate(null, Enabled("mailto:project@example.org")).Succeeded.ShouldBeTrue();
        _validator.Validate(null, Enabled("https://example.org/contact")).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EnabledWithoutContact_FailsNamingOnlyTheKeys(string? contact)
    {
        var result = _validator.Validate(null, Enabled(contact));

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldBe("Geocoding:Contact is required when Geocoding:Enabled is true.");
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("http://example.org/contact")]
    [InlineData("tel:+37060000000")]
    [InlineData("project@example.org")]
    [InlineData("mailto:pro ject@example.org")]
    [InlineData("mailto:project@example.org\r\nX-Evil: 1")]
    [InlineData("mailto:projektą@example.org")]
    [InlineData("mailto:(project)@example.org")]
    public void Validate_EnabledWithABadContact_FailsWithoutEchoingTheValue(string contact)
    {
        var result = _validator.Validate(null, Enabled(contact));

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldNotContain("example");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Validate_ContactLongerThan200_Fails()
    {
        _validator.Validate(null, Enabled("mailto:" + new string('a', 193))).Succeeded.ShouldBeTrue();
        _validator.Validate(null, Enabled("mailto:" + new string('a', 194))).Failed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Validate_Disabled_DoesNotRequireAContact()
    {
        _validator.Validate(null, new GeocodingOptions { Enabled = false, Contact = null }).Succeeded.ShouldBeTrue();
        _validator.Validate(null, new GeocodingOptions { Enabled = false, Contact = "garbage with spaces" }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("http://nominatim.openstreetmap.org/")]
    [InlineData("https://user:pw@nominatim.openstreetmap.org/")]
    [InlineData("https://nominatim.openstreetmap.org/?key=1")]
    [InlineData("https://nominatim.openstreetmap.org/#x")]
    [InlineData("https://nominatim.openstreetmap.org/search")]
    [InlineData("not a url")]
    [InlineData("")]
    [InlineData(null)]
    public void Validate_BaseUrl_MustBeHttpsWithoutCredentialsQueryOrPath(string? baseUrl)
    {
        var options = new GeocodingOptions { BaseUrl = baseUrl };

        var result = _validator.Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldStartWith("Geocoding:BaseUrl ");
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData(0, false)]
    [InlineData(999, false)]
    [InlineData(1000, true)]
    [InlineData(5000, true)]
    [InlineData(5001, false)]
    public void Validate_Timeout_IsOneToFiveSeconds(int milliseconds, bool valid)
    {
        _validator.Validate(null, new GeocodingOptions { Timeout = TimeSpan.FromMilliseconds(milliseconds) }).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData(0, false)]
    [InlineData(999, false)]
    [InlineData(1000, true)]
    [InlineData(60_000, true)]
    [InlineData(60_001, false)]
    public void Validate_MinInterval_IsNeverBelowTheOneSecondPolicyFloor(int milliseconds, bool valid)
    {
        var result = _validator.Validate(null, new GeocodingOptions { MinInterval = TimeSpan.FromMilliseconds(milliseconds) });

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldStartWith("Geocoding:MinInterval ");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Validate_LimitsAndCache_AreBounded_AndEachFailureNamesItsKey()
    {
        var options = new GeocodingOptions
        {
            PerCallerLimit = 0,
            PerCallerWindow = TimeSpan.Zero,
            CacheDuration = TimeSpan.Zero,
            EmptyCacheDuration = TimeSpan.FromDays(8),
            CacheMaxEntries = 0,
            BackOff = TimeSpan.Zero,
        };

        var failures = _validator.Validate(null, options).Failures!.ToList();

        failures.Count.ShouldBe(6);
        failures.ShouldContain(f => f.StartsWith("Geocoding:PerCallerLimit ", StringComparison.Ordinal));
        failures.ShouldContain(f => f.StartsWith("Geocoding:PerCallerWindow ", StringComparison.Ordinal));
        failures.ShouldContain(f => f.StartsWith("Geocoding:CacheDuration ", StringComparison.Ordinal));
        failures.ShouldContain(f => f.StartsWith("Geocoding:EmptyCacheDuration ", StringComparison.Ordinal));
        failures.ShouldContain(f => f.StartsWith("Geocoding:CacheMaxEntries ", StringComparison.Ordinal));
        failures.ShouldContain(f => f.StartsWith("Geocoding:BackOff ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Binding_TheShippedSettings_GivesAValidDisabledConfiguration_AndDevelopmentEnablesItWithTheProjectContact()
    {
        var shipped = Bind("appsettings.json");
        var development = Bind("appsettings.json", "appsettings.Development.json");

        shipped.Enabled.ShouldBeFalse();
        shipped.BaseUrl.ShouldBe("https://nominatim.openstreetmap.org/");
        _validator.Validate(null, shipped).Succeeded.ShouldBeTrue();
        development.Enabled.ShouldBeTrue();
        development.Contact.ShouldBe("mailto:20220547@student.ehu.lt");
        _validator.Validate(null, development).Succeeded.ShouldBeTrue();
    }

    private static GeocodingOptions Bind(params string[] files)
    {
        var builder = new ConfigurationBuilder();
        foreach (var file in files)
        {
            builder.AddJsonFile(Path.Combine(TestSupport.SourceTree.WebProject, file), optional: false);
        }

        var options = new GeocodingOptions();
        builder.Build().GetSection(GeocodingOptions.SectionName).Bind(options);
        return options;
    }
}
