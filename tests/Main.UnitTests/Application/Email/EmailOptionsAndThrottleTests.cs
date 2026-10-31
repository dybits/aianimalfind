using Main.Application.Email;

namespace Main.UnitTests.Application.Email;

/// <summary>The dispatcher options (FEAT-011 T8): defaults, validation naming only the key. The send budget and its throttle moved to the e-mail building block (FEAT-012 T1).</summary>
public sealed class EmailOptionsAndThrottleTests
{
    [Fact]
    public void Options_Defaults_AreTheBackoffTable()
    {
        var options = new EmailOptions();

        options.LeaseDuration.ShouldBe(TimeSpan.FromMinutes(15));
        options.LeaseDuration.ShouldBeGreaterThan(EmailOptions.MaxPassDuration);
        options.BackoffSteps.ShouldBe([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12)]);
        new EmailOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 30)]
    [InlineData(4, 120)]
    [InlineData(5, 360)]
    [InlineData(6, 720)]
    [InlineData(7, 720)]
    [InlineData(100, 720)]
    [InlineData(0, 1)]
    public void BackoffAfter_FollowsTheTable_AndTheLastStepRepeats(int failedAttempts, int minutes)
    {
        new EmailOptions().BackoffAfter(failedAttempts).ShouldBe(TimeSpan.FromMinutes(minutes));
    }

    [Fact]
    public void ConfiguredBackoff_ReplacesTheDefault()
    {
        var options = new EmailOptions { Backoff = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)] };

        options.BackoffAfter(1).ShouldBe(TimeSpan.FromSeconds(10));
        options.BackoffAfter(9).ShouldBe(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void Validator_ReportsEveryProblem_NamingOnlyTheKeys()
    {
        var options = new EmailOptions
        {
            Backoff = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1)],
            LeaseDuration = EmailOptions.MaxPassDuration,
        };

        var result = new EmailOptionsValidator().Validate(null, options);

        result.Failures.ShouldBe(
        [
            "Email:Backoff steps must be ascending.",
            "Email:LeaseDuration must be longer than the longest pass (10 minutes) and at most 2 hours.",
        ]);
    }

    [Fact]
    public void Validator_RejectsNonPositiveAndTooManyBackoffSteps()
    {
        var nonPositive = new EmailOptions { Backoff = [TimeSpan.Zero, TimeSpan.FromMinutes(1)] };
        var tooMany = new EmailOptions { Backoff = [.. Enumerable.Range(1, 11).Select(minutes => TimeSpan.FromMinutes(minutes))] };

        new EmailOptionsValidator().Validate(null, nonPositive).Failures!.ShouldContain("Email:Backoff steps must be positive.");
        new EmailOptionsValidator().Validate(null, tooMany).Failures!.ShouldContain("Email:Backoff must have between 1 and 10 steps.");
    }
}
