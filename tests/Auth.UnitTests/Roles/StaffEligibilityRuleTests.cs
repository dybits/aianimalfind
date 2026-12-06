using Auth.Infrastructure.Roles;

namespace Auth.UnitTests.Roles;

/// <summary>The truth table of ADR-0041: eligible = confirmed AND (no Google login OR authoritative).</summary>
public sealed class StaffEligibilityRuleTests
{
    [Theory]
    [Trait("AC", "FEAT-030/US-1/S1")]
    [Trait("AC", "FEAT-030/US-1/S3")]
    [Trait("AC", "FEAT-030/US-1/S4")]
    [Trait("AC", "FEAT-030/US-1/S5")]
    [Trait("AC", "FEAT-030/US-3/S1")]
    [Trait("AC", "FEAT-030/US-3/S2")]
    [InlineData(false, false, false, StaffEligibility.EmailNotVerified)]
    [InlineData(false, false, true, StaffEligibility.EmailNotVerified)]
    [InlineData(false, true, false, StaffEligibility.EmailNotVerified)]
    [InlineData(false, true, true, StaffEligibility.EmailNotVerified)]
    [InlineData(true, false, false, StaffEligibility.Eligible)]
    [InlineData(true, false, true, StaffEligibility.Eligible)]
    [InlineData(true, true, false, StaffEligibility.GoogleEmailNotAuthoritative)]
    [InlineData(true, true, true, StaffEligibility.Eligible)]
    public void Evaluate_FollowsTheTruthTable(bool confirmed, bool google, bool authoritative, StaffEligibility expected) =>
        StaffEligibilityRule.Evaluate(confirmed, google, authoritative).ShouldBe(expected);
}
