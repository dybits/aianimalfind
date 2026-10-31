using Microsoft.Extensions.Options;

namespace AIAnimalFind.Email.UnitTests;

/// <summary>The send budget and its throttle (moved from Main by FEAT-012 T1, ADR-0024): defaults, validation naming only the key, the limits, pauses.</summary>
public sealed class EmailSendThrottleTests
{
    private static readonly DateTimeOffset _t0 = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private static EmailSendThrottle Throttle(int perMinute = 5, int perHour = 10) =>
        new(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = perMinute, MaxPerHour = perHour }));

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void Budget_Defaults_AreMainsShareOfTheManagedDomainLimit()
    {
        var options = new EmailSendBudgetOptions();

        options.MaxPerMinute.ShouldBe(4);
        options.MaxPerHour.ShouldBe(8);
        new EmailSendBudgetOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(1000, 10000)]
    public void Budget_Validator_AcceptsTheBounds(int perMinute, int perHour)
    {
        new EmailSendBudgetOptionsValidator()
            .Validate(null, new EmailSendBudgetOptions { MaxPerMinute = perMinute, MaxPerHour = perHour })
            .Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Budget_Validator_ReportsBothProblems_NamingOnlyTheKeys()
    {
        var result = new EmailSendBudgetOptionsValidator().Validate(null, new EmailSendBudgetOptions { MaxPerMinute = 0, MaxPerHour = 20_000 });

        result.Failures.ShouldBe(
        [
            "Email:MaxPerMinute must be between 1 and 1000.",
            "Email:MaxPerHour must be between 1 and 10000.",
        ]);
    }

    [Fact]
    public void Throttle_AllowsTheMinuteBudget()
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
    public void Throttle_AllowsTheHourBudget_AndTheNextSlotIsWhenTheOldestLeavesTheHour()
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
