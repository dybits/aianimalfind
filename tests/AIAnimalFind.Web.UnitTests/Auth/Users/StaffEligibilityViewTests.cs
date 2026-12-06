using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Users;

namespace AIAnimalFind.Web.UnitTests.Auth.Users;

/// <summary>The wire value of <c>staffEligibility</c> becomes a state; anything unknown or missing is not eligible (fail closed).</summary>
public sealed class StaffEligibilityViewTests
{
    [Theory]
    [Trait("AC", "FEAT-030/US-2/S1")]
    [InlineData("Eligible", "Eligible")]
    [InlineData("EmailNotVerified", "EmailNotVerified")]
    [InlineData("GoogleEmailNotAuthoritative", "GoogleEmailNotAuthoritative")]
    [InlineData("eligible", "Unknown")]
    [InlineData("Banana", "Unknown")]
    [InlineData("", "Unknown")]
    [InlineData(null, "Unknown")]
    public void Parse_MapsKnownValues_AndTreatsTheRestAsUnknown(string? wire, string expected) =>
        StaffEligibilityView.Parse(wire).ToString().ShouldBe(expected);

    [Fact]
    [Trait("AC", "FEAT-030/US-2/S1")]
    public void OnlyEligible_HasNoHint_AndEveryStateHasAnOwnLabelAndCode()
    {
        StaffState[] states = [StaffState.Eligible, StaffState.EmailNotVerified, StaffState.GoogleEmailNotAuthoritative, StaffState.Unknown];

        StaffEligibilityView.Hint(StaffState.Eligible).ShouldBeNull();
        states.Where(state => state != StaffState.Eligible).ShouldAllBe(state => !string.IsNullOrWhiteSpace(StaffEligibilityView.Hint(state)));
        states.Select(StaffEligibilityView.Label).Distinct().Count().ShouldBe(4);
        states.Select(StaffEligibilityView.Code).Distinct().Count().ShouldBe(4);
    }
}
