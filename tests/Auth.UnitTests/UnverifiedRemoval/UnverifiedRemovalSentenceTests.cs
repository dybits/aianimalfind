using Auth.Infrastructure.UnverifiedRemoval;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>The sentence of the verification mail (FEAT-040, D7).</summary>
public sealed class UnverifiedRemovalSentenceTests
{
    private static readonly DateTimeOffset _due = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public void AMomentInTheFuture_GivesTheExactSentenceWithTheDateInUtc()
    {
        UnverifiedRemovalSentence.Format(_due, _due - TimeSpan.FromDays(7)).ShouldBe(
            "If this address is not verified by 24 December 2026, 12:00 UTC, the account is deleted. A new link does not extend this time.");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public void AMomentThatPassed_SaysDueForRemoval()
    {
        UnverifiedRemovalSentence.Format(_due, _due + TimeSpan.FromHours(3)).ShouldBe("This account is due for removal. Confirm now to keep it.");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public void NowEqualToTheMoment_IsDue()
    {
        UnverifiedRemovalSentence.Format(_due, _due).ShouldBe("This account is due for removal. Confirm now to keep it.");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public void ADateInAnotherOffset_IsShownInUtc_AndSecondsAreCutOff()
    {
        var local = new DateTimeOffset(2026, 12, 24, 14, 0, 45, TimeSpan.FromHours(2));

        UnverifiedRemovalSentence.Format(local, _due - TimeSpan.FromDays(1)).ShouldContain("24 December 2026, 12:00 UTC");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S2")]
    public void TheFormat_IsInvariant_AlsoUnderAnotherCulture()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");

            UnverifiedRemovalSentence.Format(_due, _due - TimeSpan.FromDays(7)).ShouldContain("24 December 2026, 12:00 UTC");
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }
}
