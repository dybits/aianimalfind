using Main.Infrastructure.Erasure;
using Microsoft.Extensions.Configuration;

namespace Main.UnitTests.Erasure;

public sealed class ErasureOptionsTests
{
    private static ErasureOptions Valid() => new()
    {
        RetryBackoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromHours(12)],
        WarnAfter = TimeSpan.FromDays(7),
        ErrorAfter = TimeSpan.FromDays(25),
    };

    private static string[] Failures(ErasureOptions options) => new ErasureOptionsValidator().Validate(null, options).Failures?.ToArray() ?? [];

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Valid_Passes()
    {
        new ErasureOptionsValidator().Validate(null, Valid()).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void DefaultsWithoutConfiguration_FailNamingTheBackoffKey()
    {
        Failures(new ErasureOptions()).ShouldBe(["Erasure:RetryBackoff must have between 1 and 10 steps."]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void TooManySteps_Fails()
    {
        var options = Valid();
        options.RetryBackoff = [.. Enumerable.Range(1, 11).Select(minutes => TimeSpan.FromMinutes(minutes))];

        Failures(options).ShouldBe(["Erasure:RetryBackoff must have between 1 and 10 steps."]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void NotAscendingSteps_Fail()
    {
        var options = Valid();
        options.RetryBackoff = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5)];

        Failures(options).ShouldBe(["Erasure:RetryBackoff steps must be ascending."]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void NonPositiveStep_Fails()
    {
        var options = Valid();
        options.RetryBackoff = [TimeSpan.Zero, TimeSpan.FromMinutes(5)];

        Failures(options).ShouldContain("Erasure:RetryBackoff steps must be positive.");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void ErrorAfter_MustBeAboveWarnAfter_AndBelowThirtyDays()
    {
        var options = Valid();
        options.ErrorAfter = options.WarnAfter;
        Failures(options).ShouldBe(["Erasure:ErrorAfter must be greater than Erasure:WarnAfter."]);

        options.ErrorAfter = TimeSpan.FromDays(30);
        Failures(options).ShouldBe(["Erasure:ErrorAfter must be less than 30 days."]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void WarnAfter_MustBePositive()
    {
        var options = Valid();
        options.WarnAfter = TimeSpan.Zero;

        Failures(options).ShouldContain("Erasure:WarnAfter must be positive.");
    }

    [Fact]
    public void Messages_NameOnlyTheKeys_NeverAConfiguredValue()
    {
        var options = new ErasureOptions { RetryBackoff = [TimeSpan.FromMinutes(7), TimeSpan.FromMinutes(3)], WarnAfter = TimeSpan.FromDays(31), ErrorAfter = TimeSpan.FromDays(40) };

        var failures = Failures(options);

        failures.ShouldNotBeEmpty();
        failures.ShouldAllBe(failure => failure.StartsWith("Erasure:", StringComparison.Ordinal));
        failures.ShouldAllBe(failure => !failure.Contains("00:") && !failure.Contains("31") && !failure.Contains("40"));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 720)]
    [InlineData(4, 720)]
    [InlineData(0, 1)]
    public void BackoffAfter_UsesTheStepOfTheFailureNumber_AndTheLastStepRepeats(int failedAttempts, int expectedMinutes)
    {
        var options = new ErasureOptions { RetryBackoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromHours(12)] };

        options.BackoffAfter(failedAttempts).ShouldBe(TimeSpan.FromMinutes(expectedMinutes));
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void TheShippedAppsettings_BindAndValidate()
    {
        var path = Path.Combine(TestSupport.SourceTree.MainApi, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path).Build();

        var options = configuration.GetSection(ErasureOptions.SectionName).Get<ErasureOptions>()!;

        options.RetryBackoff.Length.ShouldBe(6);
        options.RetryBackoff[0].ShouldBe(TimeSpan.FromMinutes(1));
        options.RetryBackoff[^1].ShouldBe(TimeSpan.FromHours(12));
        options.WarnAfter.ShouldBe(TimeSpan.FromDays(7));
        options.ErrorAfter.ShouldBe(TimeSpan.FromDays(25));
        new ErasureOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }
}
