using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>The settings of the automatic removal (FEAT-040, ADR-0043): ranges, names in the messages, the shipped file.</summary>
public sealed class UnverifiedRemovalOptionsTests
{
    private static readonly UnverifiedRemovalOptionsValidator _validator = new();

    private static UnverifiedRemovalOptions Valid() => new()
    {
        Mode = UnverifiedRemovalMode.Remove,
        Period = TimeSpan.FromDays(7),
        MaxPerRun = 10,
        StopAbove = 20,
    };

    private static ValidateOptionsResult Check(UnverifiedRemovalOptions options) => _validator.Validate(null, options);

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public void TheShippedValues_AreValid()
    {
        Check(Valid()).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public void TheDefaults_AreValid_AndSwitchedOff()
    {
        var defaults = new UnverifiedRemovalOptions();

        Check(defaults).Succeeded.ShouldBeTrue();
        defaults.Mode.ShouldBe(UnverifiedRemovalMode.Off);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S7")]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void Period_IsBetweenThreeAndThirtyWholeDays(int days, bool valid)
    {
        var options = Valid();
        options.Period = TimeSpan.FromDays(days);

        Check(options).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S7")]
    [InlineData("7.12:00:00")]
    [InlineData("7.00:00:01")]
    [InlineData("0.00:00:00")]
    [InlineData("-7.00:00:00")]
    public void Period_ThatIsNotWholeDays_OrOutOfRange_IsRefused_NamingOnlyTheKey(string period)
    {
        var options = Valid();
        options.Period = TimeSpan.Parse(period, System.Globalization.CultureInfo.InvariantCulture);

        var result = Check(options);

        result.Failed.ShouldBeTrue();
        result.Failures!.ShouldHaveSingleItem().ShouldStartWith(UnverifiedRemovalOptions.PeriodKey);
        result.Failures!.Single().ShouldNotContain(period);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S7")]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void MaxPerRun_IsBetweenOneAndFifty(int value, bool valid)
    {
        var options = Valid();
        options.MaxPerRun = value;
        options.StopAbove = 100;

        Check(options).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S7")]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    [InlineData(0, false)]
    public void StopAbove_IsNotBelowMaxPerRun_AndAtMostFiveHundred(int value, bool valid)
    {
        var options = Valid();
        options.StopAbove = value;

        Check(options).Succeeded.ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public void AnUnknownMode_IsRefused()
    {
        var options = Valid();
        options.Mode = (UnverifiedRemovalMode)7;

        Check(options).Failures!.ShouldHaveSingleItem().ShouldStartWith(UnverifiedRemovalOptions.ModeKey);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public void SeveralFailures_AreAllReported()
    {
        var options = new UnverifiedRemovalOptions { Mode = (UnverifiedRemovalMode)9, Period = TimeSpan.FromDays(1), MaxPerRun = 0, StopAbove = 0 };

        Check(options).Failures!.Count().ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public void TheValidator_IsRegisteredAndBoundFromTheSection()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UnverifiedRemoval:Mode"] = "Announce",
            ["UnverifiedRemoval:Period"] = "5.00:00:00",
            ["UnverifiedRemoval:MaxPerRun"] = "3",
            ["UnverifiedRemoval:StopAbove"] = "8",
        }).Build();
        var services = new ServiceCollection().AddAuthUnverifiedRemoval(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<UnverifiedRemovalOptions>>().Value;

        options.Mode.ShouldBe(UnverifiedRemovalMode.Announce);
        options.Period.ShouldBe(TimeSpan.FromDays(5));
        options.MaxPerRun.ShouldBe(3);
        options.StopAbove.ShouldBe(8);
        provider.GetServices<IValidateOptions<UnverifiedRemovalOptions>>().ShouldContain(v => v is UnverifiedRemovalOptionsValidator);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public void AnInvalidSection_FailsWhenTheOptionsAreRead_NamingTheKeyOnly()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["UnverifiedRemoval:Mode"] = "Remove",
            ["UnverifiedRemoval:Period"] = "1.00:00:00",
        }).Build();
        using var provider = new ServiceCollection().AddAuthUnverifiedRemoval(configuration).BuildServiceProvider();

        var failure = Should.Throw<OptionsValidationException>(() => _ = provider.GetRequiredService<IOptions<UnverifiedRemovalOptions>>().Value);

        failure.Failures.ShouldHaveSingleItem().ShouldStartWith(UnverifiedRemovalOptions.PeriodKey);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public void TheShippedAppSettings_Validate_AndSayRemoveSevenDaysTenTwenty()
    {
        var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Auth", "Auth.Api", "appsettings.json"));
        var configuration = new ConfigurationBuilder().AddJsonFile(file, optional: false).Build();

        var options = configuration.GetSection(UnverifiedRemovalOptions.SectionName).Get<UnverifiedRemovalOptions>().ShouldNotBeNull();

        options.Mode.ShouldBe(UnverifiedRemovalMode.Remove);
        options.Period.ShouldBe(TimeSpan.FromDays(7));
        options.MaxPerRun.ShouldBe(10);
        options.StopAbove.ShouldBe(20);
        Check(options).Succeeded.ShouldBeTrue();
    }
}
