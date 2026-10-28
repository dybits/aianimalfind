using Main.Application.Email;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Application.Email;

/// <summary>The dispatcher options and the send budget (FEAT-011 T8): defaults, validation naming only the key, 5 per minute and 10 per hour, pauses.</summary>
public sealed class EmailOptionsAndThrottleTests
{
    private static readonly DateTimeOffset _t0 = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private static EmailSendThrottle Throttle(int perMinute = 5, int perHour = 10) =>
        new(Options.Create(new EmailOptions { MaxPerMinute = perMinute, MaxPerHour = perHour }));

    [Fact]
    public void Options_Defaults_AreTheManagedDomainLimitsAndTheBackoffTable()
    {
        var options = new EmailOptions();

        options.MaxPerMinute.ShouldBe(5);
        options.MaxPerHour.ShouldBe(10);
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
            MaxPerMinute = 0,
            MaxPerHour = 20_000,
            Backoff = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1)],
            LeaseDuration = EmailOptions.MaxPassDuration,
        };

        var result = new EmailOptionsValidator().Validate(null, options);

        result.Failures.ShouldBe(
        [
            "Email:MaxPerMinute must be between 1 and 1000.",
            "Email:MaxPerHour must be between 1 and 10000.",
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

    [Fact]
    public void Throttle_AllowsFivePerMinute()
    {
        var throttle = Throttle();

        throttle.Allowance(_t0).ShouldBe(5);
        for (var index = 0; index < 5; index++)
        {
            throttle.Record(_t0.AddSeconds(index));
        }

        throttle.Allowance(_t0.AddSeconds(30)).ShouldBe(0);
        throttle.NextAvailableAt(_t0.AddSeconds(30)).ShouldBe(_t0.AddMinutes(1));
        throttle.Allowance(_t0.AddMinutes(1)).ShouldBe(1);
        throttle.Allowance(_t0.AddMinutes(1).AddSeconds(4)).ShouldBe(5);
    }

    [Fact]
    public void Throttle_AllowsTenPerHour_AndTheNextSlotIsWhenTheOldestLeavesTheHour()
    {
        var throttle = Throttle();
        for (var index = 0; index < 10; index++)
        {
            throttle.Record(_t0.AddMinutes(index * 2));
        }

        var now = _t0.AddMinutes(30);
        throttle.Allowance(now).ShouldBe(0);
        throttle.NextAvailableAt(now).ShouldBe(_t0.AddHours(1));
        throttle.Allowance(_t0.AddHours(1)).ShouldBe(1);
    }

    [Fact]
    public void Throttle_AllowanceIsTheSmallerOfTheTwoRemainders()
    {
        var throttle = Throttle();
        for (var index = 0; index < 8; index++)
        {
            throttle.Record(_t0.AddMinutes(index * 3));
        }

        // Nothing in the last minute (5 left per minute), but only 2 left in the hour.
        throttle.Allowance(_t0.AddMinutes(30)).ShouldBe(2);
    }

    [Fact]
    public void Throttle_Pause_BlocksEverythingUntilItEnds_AndNeverShortensALongerPause()
    {
        var throttle = Throttle();

        throttle.PauseUntil(_t0.AddMinutes(10));
        throttle.PauseUntil(_t0.AddMinutes(2));

        throttle.Allowance(_t0.AddMinutes(9)).ShouldBe(0);
        throttle.NextAvailableAt(_t0.AddMinutes(9)).ShouldBe(_t0.AddMinutes(10));
        throttle.Allowance(_t0.AddMinutes(10)).ShouldBe(5);
        throttle.NextAvailableAt(_t0.AddMinutes(10)).ShouldBe(_t0.AddMinutes(10));
    }

    [Fact]
    public void Throttle_WhenAvailable_NextAvailableIsNow()
    {
        Throttle().NextAvailableAt(_t0).ShouldBe(_t0);
    }

    [Fact]
    public void Throttle_UsesTheConfiguredLimits()
    {
        var throttle = Throttle(perMinute: 2, perHour: 3);

        throttle.Record(_t0);
        throttle.Record(_t0);
        throttle.Allowance(_t0).ShouldBe(0);
        throttle.Allowance(_t0.AddMinutes(1)).ShouldBe(1);
    }
}
