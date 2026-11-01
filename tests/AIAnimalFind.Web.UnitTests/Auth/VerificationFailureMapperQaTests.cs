using AIAnimalFind.Web.Auth;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases of the verification failure mapping (FEAT-013): header-only waits, unknown problem codes, unusable answers.</summary>
public sealed class VerificationFailureMapperQaTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));

    private static AuthCallFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null, DateTimeOffset? retryAt = null) =>
        new(status, AuthCallFailure.NoFieldErrors, retryAfter, null, null, ProblemCode: code, RetryAt: retryAt);

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public void Cooldown_WithOnlyARetryAfterHeader_GetsTheRetryTimeFromTheClock()
    {
        var failure = VerificationFailureMapper.Map(Failure(429, VerificationFailureMapper.CooldownCode, TimeSpan.FromSeconds(42)), _time);

        failure.Kind.ShouldBe(VerificationFailureKind.Cooldown);
        failure.RetryAt.ShouldBe(_time.GetUtcNow().AddSeconds(42));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public void HourlyLimit_PrefersTheRetryAtOfTheBody()
    {
        var at = _time.GetUtcNow().AddMinutes(33);

        var failure = VerificationFailureMapper.Map(Failure(429, VerificationFailureMapper.HourlyLimitCode, TimeSpan.FromSeconds(5), at), _time);

        failure.Kind.ShouldBe(VerificationFailureKind.HourlyLimit);
        failure.RetryAt.ShouldBe(at);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S3")]
    [InlineData(null)]
    [InlineData("something-else")]
    public void Gone_WithoutTheExpiredCode_IsNoLongerValid_NeverExpired(string? code) =>
        VerificationFailureMapper.Map(Failure(410, code), _time).Kind.ShouldBe(VerificationFailureKind.LinkNoLongerValid);

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S4")]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(404)]
    [InlineData(503)]
    public void UnexpectedStatusesOrUnknownCodes_ShowTheNeutralTryAgainText(int status)
    {
        var failure = VerificationFailureMapper.Map(Failure(status, "unknown-code"), _time);

        failure.Text.ShouldBe(UiText.VerificationTryAgainInAFewMinutes);
        failure.Kind.ShouldBe(VerificationFailureKind.Unavailable);
    }
}
