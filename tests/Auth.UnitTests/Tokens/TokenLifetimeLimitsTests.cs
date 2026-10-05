using Auth.Infrastructure.Tokens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Tokens;

/// <summary>An access token cannot be revoked and a refresh session must end, so both lifetimes are capped at start-up.</summary>
public sealed class TokenLifetimeLimitsTests
{
    private static string[] StartupFailures<TOptions>(string sectionName, string key, string value)
        where TOptions : class
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        var services = new ServiceCollection();
        services.AddOptions<TOptions>()
            .Bind(configuration.GetSection(sectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        using var provider = services.BuildServiceProvider();

        try
        {
            provider.GetRequiredService<IStartupValidator>().Validate();
            return [];
        }
        catch (OptionsValidationException exception)
        {
            return [.. exception.Failures];
        }
    }

    [Theory]
    [InlineData("00:00:00", false)]
    [InlineData("00:00:59", false)]
    [InlineData("00:01:00", true)]
    [InlineData("00:15:00", true)]
    [InlineData("01:00:00", true)]
    [InlineData("01:00:01", false)]
    [InlineData("7.00:00:00", false)]
    [Trait("AC", "US-2/S4")]
    public void AccessTokenLifetime_IsLimitedToOneToSixtyMinutes(string value, bool valid)
    {
        var failures = StartupFailures<JwtOptions>(JwtOptions.SectionName, "Jwt:AccessTokenLifetime", value);

        failures.Where(failure => failure.Contains("AccessTokenLifetime", StringComparison.Ordinal)).Any().ShouldBe(!valid);
    }

    [Theory]
    [InlineData("00:00:00", false)]
    [InlineData("14.00:00:00", true)]
    [InlineData("30.00:00:00", true)]
    [InlineData("30.00:00:01", false)]
    [InlineData("365.00:00:00", false)]
    [Trait("AC", "US-8/S2")]
    public void RefreshLifetime_IsLimitedToThirtyDays(string value, bool valid)
    {
        var failures = StartupFailures<RefreshTokenOptions>(RefreshTokenOptions.SectionName, "RefreshTokens:Lifetime", value);

        (failures.Length == 0).ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public void FailureMessages_NameTheSettingAndTheRangeButNotTheConfiguredValue()
    {
        var failure = StartupFailures<RefreshTokenOptions>(RefreshTokenOptions.SectionName, "RefreshTokens:Lifetime", "99.00:00:00").ShouldHaveSingleItem();

        failure.ShouldContain("Lifetime");
        failure.ShouldContain("30.00:00:00");
        failure.ShouldNotContain("99.");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Defaults_AreInsideTheLimits()
    {
        new JwtOptions().AccessTokenLifetime.ShouldBe(TimeSpan.FromMinutes(15));
        new RefreshTokenOptions().Lifetime.ShouldBe(TimeSpan.FromDays(14));
    }
}
