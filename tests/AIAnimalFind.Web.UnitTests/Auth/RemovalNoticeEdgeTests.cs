using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases of the sentence (FEAT-040, 02-architecture 2.7): sub-second ticks, a long period, offsets of the clock values.</summary>
public sealed class RemovalNoticeEdgeTests
{
    private static readonly DateTimeOffset _due = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static string? At(TimeSpan left) => RemovalNotice.For(_due, _due - left);

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void OneTickAround24Hours_AndZero_FallOnTheRightSide()
    {
        At(TimeSpan.FromHours(24) + TimeSpan.FromTicks(1)).ShouldStartWith("Account will be deleted in 2 days");
        At(TimeSpan.FromHours(24)).ShouldStartWith("Less than a day left");
        At(TimeSpan.FromTicks(1)).ShouldStartWith("Less than a day left");
        At(TimeSpan.Zero).ShouldStartWith("Account is due for removal");
        At(-TimeSpan.FromTicks(1)).ShouldStartWith("Account is due for removal");
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S1")]
    [InlineData(3)]
    [InlineData(14)]
    [InlineData(30)]
    public void AnyPeriodOfTheSetting_ShowsExactlyThatManyDays_AtTheStart_AndOneLessAfterAFullDay(int period)
    {
        At(TimeSpan.FromDays(period)).ShouldStartWith($"Account will be deleted in {period} days");
        At(TimeSpan.FromDays(period) - TimeSpan.FromDays(1)).ShouldStartWith($"Account will be deleted in {period - 1} days");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void TheClockInAnotherOffset_GivesTheSameSentenceAsUtc()
    {
        var now = _due - TimeSpan.FromHours(50);
        RemovalNotice.For(_due, now.ToOffset(TimeSpan.FromHours(-8))).ShouldBe(RemovalNotice.For(_due, now));
        RemovalNotice.For(_due.ToOffset(TimeSpan.FromHours(5.5)), now).ShouldBe(RemovalNotice.For(_due, now));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void ADistantPast_AndAHugeFuture_DoNotThrow()
    {
        RemovalNotice.For(_due, DateTimeOffset.MaxValue).ShouldStartWith("Account is due for removal");
        RemovalNotice.For(_due, DateTimeOffset.MinValue.AddYears(1)).ShouldNotBeNull();
    }
}
