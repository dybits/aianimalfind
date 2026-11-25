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
    public void Budget_Defaults_AreTheSafeMinimumShare()
    {
        var options = new EmailSendBudgetOptions();

        options.MaxPerMinute.ShouldBe(1);
        options.MaxPerHour.ShouldBe(2);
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

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S2")]
    public void TryAcquire_WithBudget_ReturnsTrueAndRecords()
    {
        var throttle = Throttle(perMinute: 5, perHour: 2);

        throttle.TryAcquire(_t0).ShouldBeTrue();

        throttle.Allowance(_t0).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S2")]
    public void TryAcquire_BudgetUsedUp_ReturnsFalseAndRecordsNothing()
    {
        var throttle = Throttle(perMinute: 1, perHour: 2);
        throttle.TryAcquire(_t0).ShouldBeTrue();

        throttle.TryAcquire(_t0.AddSeconds(5)).ShouldBeFalse();

        throttle.Allowance(_t0.AddMinutes(2)).ShouldBe(1);
        throttle.TryAcquire(_t0.AddMinutes(2)).ShouldBeTrue();
        throttle.TryAcquire(_t0.AddMinutes(4)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public void TryAcquire_ReserveOne_LeavesTheLastHourlySend()
    {
        var throttle = Throttle(perMinute: 5, perHour: 2);

        throttle.TryAcquire(_t0, 1).ShouldBeTrue();
        throttle.TryAcquire(_t0.AddSeconds(1), 1).ShouldBeFalse();

        throttle.Allowance(_t0.AddSeconds(1)).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public void TryAcquire_ReserveZero_UsesTheLastHourlySend()
    {
        var throttle = Throttle(perMinute: 5, perHour: 2);

        throttle.TryAcquire(_t0, 1).ShouldBeTrue();
        throttle.TryAcquire(_t0.AddSeconds(1), 0).ShouldBeTrue();
        throttle.TryAcquire(_t0.AddSeconds(2), 0).ShouldBeFalse();
    }

    [Fact]
    public void TryAcquire_WhilePaused_ReturnsFalse()
    {
        var throttle = Throttle();
        throttle.PauseUntil(_t0.AddMinutes(10));

        throttle.TryAcquire(_t0).ShouldBeFalse();
        throttle.TryAcquire(_t0.AddMinutes(10)).ShouldBeTrue();
    }

    [Fact]
    public void TryAcquire_NegativeReserve_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Throttle().TryAcquire(_t0, -1));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public void TryAcquire_ParallelCalls_NeverExceedTheBudget()
    {
        var throttle = Throttle(perMinute: 100, perHour: 2);
        var granted = 0;

        Parallel.For(0, 50, new ParallelOptions { MaxDegreeOfParallelism = 50 }, _ =>
        {
            if (throttle.TryAcquire(_t0))
            {
                Interlocked.Increment(ref granted);
            }
        });

        granted.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public void Seed_CountsTowardMinuteAndHour()
    {
        var throttle = Throttle(perMinute: 2, perHour: 3);
        var now = _t0.AddMinutes(30);

        throttle.Seed([now.AddSeconds(-30), now.AddMinutes(-20)]);

        throttle.Allowance(now).ShouldBe(1);
        throttle.TryAcquire(now).ShouldBeTrue();
        throttle.TryAcquire(now).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public void Seed_DropsSendsOlderThanAnHour()
    {
        var throttle = Throttle(perMinute: 1, perHour: 2);
        var now = _t0.AddHours(2);

        throttle.Seed([now.AddMinutes(-90), now.AddMinutes(-61), now.AddMinutes(-10)]);

        throttle.Allowance(now).ShouldBe(1);
        throttle.NextAvailableAt(now).ShouldBe(now);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public void Seed_NextAvailableAt_IsTheOldestSeededSendPlusAnHour()
    {
        var throttle = Throttle(perMinute: 1, perHour: 2);
        var now = _t0.AddMinutes(50);
        var oldest = now.AddMinutes(-40);

        throttle.Seed([now.AddMinutes(-10), oldest]);

        throttle.NextAvailableAt(now).ShouldBe(oldest.AddHours(1));
    }

    [Fact]
    public void Seed_KeepsListSorted_AndKeepsDuplicates()
    {
        var throttle = Throttle(perMinute: 10, perHour: 3);
        var now = _t0.AddMinutes(50);

        throttle.Seed([now.AddMinutes(-5), now.AddMinutes(-40), now.AddMinutes(-5)]);

        throttle.Allowance(now).ShouldBe(0);
        throttle.NextAvailableAt(now).ShouldBe(now.AddMinutes(-40).AddHours(1));
    }

    [Fact]
    public void Seed_DoesNotChangeAPause_AndEmptyIsANoOp()
    {
        var throttle = Throttle();
        var now = _t0;
        throttle.PauseUntil(now.AddMinutes(5));

        throttle.Seed([]);
        throttle.Seed([now.AddMinutes(-30)]);

        throttle.NextAvailableAt(now).ShouldBe(now.AddMinutes(5));
    }

    [Fact]
    public async Task Seed_IsThreadSafe()
    {
        var throttle = Throttle(perMinute: 1000, perHour: 10000);
        var now = _t0.AddMinutes(30);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => throttle.Seed([now.AddSeconds(-i), now.AddSeconds(-i - 1)]), TestContext.Current.CancellationToken)));

        throttle.Allowance(now).ShouldBe(1000 - 40);
    }

    [Fact]
    public void NoSeed_BehavesAsBefore()
    {
        var throttle = Throttle();

        throttle.Allowance(_t0).ShouldBe(5);
    }
}
