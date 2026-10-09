using Auth.Infrastructure.Google;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Google;

public sealed class GoogleOptionsValidatorTests
{
    public const string FakeClientId = "000000000000-fakeclientidfortests.apps.googleusercontent.com";

    private static readonly GoogleOptionsValidator _validator = new();

    private static ValidateOptionsResult Validate(GoogleOptions options) => _validator.Validate(null, options);

    private static GoogleOptions Enabled(string? clientId = FakeClientId) => new() { Enabled = true, ClientId = clientId };

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void Validate_Disabled_RequiresNothing()
    {
        Validate(new GoogleOptions()).Succeeded.ShouldBeTrue();
        Validate(new GoogleOptions { Enabled = false, ClientId = "not-a-client-id", MaxTokenAge = TimeSpan.FromHours(5), ClockSkew = TimeSpan.FromHours(5) }).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void Options_Defaults_AreDisabledWithFiveMinutesAgeAndOneMinuteSkew()
    {
        var options = new GoogleOptions();

        options.Enabled.ShouldBeFalse();
        options.ClientId.ShouldBeNull();
        options.MaxTokenAge.ShouldBe(TimeSpan.FromMinutes(5));
        options.ClockSkew.ShouldBe(TimeSpan.FromMinutes(1));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_EnabledWithAValidClientId_Succeeds()
    {
        Validate(Enabled()).Succeeded.ShouldBeTrue();
        Validate(Enabled("123456789012-abc123def456ghi789.apps.googleusercontent.com")).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_EnabledWithoutAClientId_FailsNamingTheKeyOnly(string? clientId)
    {
        var result = Validate(Enabled(clientId));

        result.Failed.ShouldBeTrue();
        var failure = result.Failures.ShouldHaveSingleItem();
        failure.ShouldContain("Authentication:Google:ClientId");
        failure.ShouldContain("Authentication:Google:Enabled");
    }

    [Theory]
    [InlineData("not-a-client-id")]
    [InlineData("123456789012.apps.googleusercontent.com")]
    [InlineData("-abc.apps.googleusercontent.com")]
    [InlineData("12345-ABC.apps.googleusercontent.com")]
    [InlineData("12345-abc.apps.googleusercontent.com.evil.example")]
    [InlineData("https://12345-abc.apps.googleusercontent.com")]
    [InlineData("12345-abc.apps.googleusercontent.com\n")]
    [InlineData("12345-abc_def.apps.googleusercontent.com")]
    [InlineData("abc-123.apps.googleusercontent.com")]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_EnabledWithAMalformedClientId_FailsNamingTheKeyAndNeverTheValue(string clientId)
    {
        var result = Validate(Enabled(clientId));

        result.Failed.ShouldBeTrue();
        var failure = result.Failures.ShouldHaveSingleItem();
        failure.ShouldContain("Authentication:Google:ClientId");
        failure.ShouldNotContain(clientId.Trim());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_EnabledWithAnOversizedClientId_Fails()
    {
        var clientId = "1-" + new string('a', 300) + ".apps.googleusercontent.com";

        Validate(Enabled(clientId)).Failed.ShouldBeTrue();
    }

    [Theory]
    [InlineData("00:01:00", true)]
    [InlineData("00:05:00", true)]
    [InlineData("00:10:00", true)]
    [InlineData("00:00:59", false)]
    [InlineData("00:10:01", false)]
    [InlineData("00:00:00", false)]
    [InlineData("-00:05:00", false)]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_MaxTokenAge_MustBeBetweenOneAndTenMinutes(string age, bool valid)
    {
        var options = Enabled();
        options.MaxTokenAge = TimeSpan.Parse(age, System.Globalization.CultureInfo.InvariantCulture);

        var result = Validate(options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("Authentication:Google:MaxTokenAge");
        }
    }

    [Theory]
    [InlineData("00:00:00", true)]
    [InlineData("00:01:00", true)]
    [InlineData("00:05:00", true)]
    [InlineData("00:05:01", false)]
    [InlineData("-00:00:01", false)]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_ClockSkew_MustBeBetweenZeroAndFiveMinutes(string skew, bool valid)
    {
        var options = Enabled();
        options.ClockSkew = TimeSpan.Parse(skew, System.Globalization.CultureInfo.InvariantCulture);

        var result = Validate(options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("Authentication:Google:ClockSkew");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Validate_SeveralProblems_AreAllReportedWithoutAnyValue()
    {
        var options = Enabled("nope");
        options.MaxTokenAge = TimeSpan.FromHours(1);
        options.ClockSkew = TimeSpan.FromHours(1);

        var result = Validate(options);

        var failures = result.Failures.ShouldNotBeNull().ToList();
        failures.Count.ShouldBe(3);
        failures.ShouldAllBe(failure => !failure.Contains("nope") && !failure.Contains("01:00:00"));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S4")]
    public void IsValidClientId_TheFakeClientIdOfTheTestsHasTheRealShape()
    {
        GoogleOptionsValidator.IsValidClientId(FakeClientId).ShouldBeTrue();
        GoogleOptionsValidator.IsValidClientId(null).ShouldBeFalse();
        GoogleOptionsValidator.IsValidClientId(string.Empty).ShouldBeFalse();
    }
}
