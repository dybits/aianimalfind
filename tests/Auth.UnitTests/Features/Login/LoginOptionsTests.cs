using System.Globalization;
using Auth.Api.Features.Login;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Features.Login;

public sealed class LoginOptionsTests
{
    private readonly LoginOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "US-5/S3")]
    public void Default_Floor_Is300Milliseconds()
    {
        new LoginOptions().MinResponseDuration.ShouldBe(TimeSpan.FromMilliseconds(300));
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(300, true)]
    [InlineData(2000, true)]
    [InlineData(99, false)]
    [InlineData(0, false)]
    [InlineData(2001, false)]
    [InlineData(60000, false)]
    [Trait("AC", "US-5/S3")]
    public void Validate_Floor_MustBeBetween100MillisecondsAndTwoSeconds(int milliseconds, bool valid)
    {
        var result = _validator.Validate(null, new LoginOptions { MinResponseDuration = TimeSpan.FromMilliseconds(milliseconds) });

        result.Succeeded.ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public void Validate_InvalidFloor_NamesTheKeyOnly()
    {
        var result = _validator.Validate(null, new LoginOptions { MinResponseDuration = TimeSpan.FromMilliseconds(5) });

        var message = result.FailureMessage.ShouldNotBeNull();
        message.ShouldContain("'Login:MinResponseDuration'");
        message.ShouldNotContain("00:00:00.005");
    }

    [Theory]
    [InlineData("00:00:00.050", false)]
    [InlineData("00:00:00.250", true)]
    [InlineData("00:00:05", false)]
    [Trait("AC", "US-5/S3")]
    public void StartupValidation_ConfiguredFloor_IsChecked(string value, bool valid)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Login:MinResponseDuration"] = value }).Build();
        var services = new ServiceCollection();
        services.AddAuthLoginOptions(configuration);
        using var provider = services.BuildServiceProvider();

        if (valid)
        {
            Should.NotThrow(provider.GetRequiredService<IStartupValidator>().Validate);
            provider.GetRequiredService<IOptions<LoginOptions>>().Value.MinResponseDuration.ShouldBe(TimeSpan.Parse(value, CultureInfo.InvariantCulture));
        }
        else
        {
            Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate).Message.ShouldContain("Login:MinResponseDuration");
        }
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public void StartupValidation_NothingConfigured_UsesTheDefault()
    {
        var services = new ServiceCollection();
        services.AddAuthLoginOptions(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        Should.NotThrow(provider.GetRequiredService<IStartupValidator>().Validate);
        provider.GetRequiredService<IOptions<LoginOptions>>().Value.MinResponseDuration.ShouldBe(TimeSpan.FromMilliseconds(300));
    }
}
