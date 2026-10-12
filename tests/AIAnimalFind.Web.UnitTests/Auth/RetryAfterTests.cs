using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class RetryAfterTests
{
    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData("45", 45)]
    [InlineData(" 120 ", 120)]
    [InlineData("1800", 1800)]
    [InlineData("1", 1)]
    [InlineData("86400", 86400)]
    public void Parse_DeltaSeconds_ReturnsTheWait(string value, int seconds)
    {
        RetryAfter.Parse(value).ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("+5")]
    [InlineData("86401")]
    [InlineData("99999999999999999999")]
    [InlineData("Wed, 21 Oct 2026 07:28:00 GMT")]
    public void Parse_MissingGarbageOrHttpDate_ReturnsNull(string? value)
    {
        RetryAfter.Parse(value).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(45, "45 seconds")]
    [InlineData(60, "60 seconds")]
    [InlineData(120, "120 seconds")]
    [InlineData(121, "3 minutes")]
    [InlineData(180, "3 minutes")]
    [InlineData(181, "4 minutes")]
    [InlineData(1800, "30 minutes")]
    [InlineData(1, "1 second")]
    public void Describe_UsesSecondsUpToTwoMinutesThenRoundedUpMinutes(int seconds, string expected)
    {
        RetryAfter.Describe(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public void Describe_FractionOfASecond_RoundsUpToOneSecond()
    {
        RetryAfter.Describe(TimeSpan.FromMilliseconds(200)).ShouldBe("1 second");
        RetryAfter.Describe(TimeSpan.Zero).ShouldBe("1 second");
    }
}
