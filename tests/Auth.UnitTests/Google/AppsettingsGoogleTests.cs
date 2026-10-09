using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.Google;
using Microsoft.Extensions.Configuration;

namespace Auth.UnitTests.Google;

/// <summary>
/// Only the committed settings files (copied next to the test assembly) are read. Google sign-in is off by default, the
/// ID-token flow has no client secret, and no Google value is ever a secret that belongs in a file.
/// </summary>
public sealed class AppsettingsGoogleTests
{
    private static IConfigurationRoot Load(params string[] files)
    {
        var builder = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory);
        foreach (var file in files)
        {
            builder.AddJsonFile(file, optional: false);
        }

        return builder.Build();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void Appsettings_Base_HasGoogleSignInDisabledAndNoClientId()
    {
        var google = Load("appsettings.json").GetSection(GoogleOptions.SectionName);

        google["Enabled"].ShouldBe("False", StringCompareShould.IgnoreCase);
        google["ClientId"].ShouldBeNull();
        google["MaxTokenAge"].ShouldBe("00:05:00");
        google["ClockSkew"].ShouldBe("00:01:00");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void Appsettings_Base_BindsToTheDefaultsOfTheOptions()
    {
        var options = Load("appsettings.json").GetSection(GoogleOptions.SectionName).Get<GoogleOptions>().ShouldNotBeNull();

        options.Enabled.ShouldBeFalse();
        options.MaxTokenAge.ShouldBe(new GoogleOptions().MaxTokenAge);
        options.ClockSkew.ShouldBe(new GoogleOptions().ClockSkew);
        new GoogleOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [Trait("AC", "FEAT-003/US-4/S1")]
    [Trait("AC", "FEAT-003/US-4/S4")]
    public void CommittedSettings_HaveNoGoogleClientSecretUnderAnyName(string file)
    {
        var google = Load(file).GetSection(GoogleOptions.SectionName);

        var keys = google.GetChildren().Select(child => child.Key).ToList();

        keys.ShouldAllBe(key => !key.Contains("secret", StringComparison.OrdinalIgnoreCase));
        string[] allowed = ["ClientId", "ClockSkew", "Enabled", "MaxTokenAge"];
        keys.ShouldAllBe(key => allowed.Contains(key), "only the documented non-secret keys are committed under Authentication:Google");
        google["ClientSecret"].ShouldBeNull();
        google["Secret"].ShouldBeNull();
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [Trait("AC", "FEAT-003/US-4/S4")]
    public void CommittedSettings_KeepTheVaultAllowListAtTwoSecrets(string file)
    {
        // Nothing about Google was added to the vault: no Google key is a secret key, and none is present in any file.
        AuthSecrets.ConfigurationKeys.Count.ShouldBe(2);
        AuthSecrets.ConfigurationKeys.ShouldAllBe(key => !key.Contains("Google", StringComparison.OrdinalIgnoreCase));
        var configuration = Load(file);
        foreach (var key in AuthSecrets.ConfigurationKeys)
        {
            configuration[key].ShouldBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void AppsettingsDevelopment_IfGoogleIsEnabledTheClientIdMatchesTheRegex()
    {
        var options = Load("appsettings.json", "appsettings.Development.json").GetSection(GoogleOptions.SectionName).Get<GoogleOptions>().ShouldNotBeNull();

        if (options.Enabled)
        {
            GoogleOptionsValidator.IsValidClientId(options.ClientId).ShouldBeTrue("Authentication:Google:ClientId must be a Google OAuth client ID when Google sign-in is enabled");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S9")]
    public void Appsettings_Base_HasTheGoogleRateLimitOfTwentyPerMinutePerSixSegments()
    {
        var rule = Load("appsettings.json").GetSection("RateLimiting:Google");

        rule["PermitLimit"].ShouldBe("20");
        rule["Window"].ShouldBe("00:01:00");
        rule["Segments"].ShouldBe("6");
    }
}
