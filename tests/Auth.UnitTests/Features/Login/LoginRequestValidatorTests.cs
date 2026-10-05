using Auth.Api.Features.Login;

namespace Auth.UnitTests.Features.Login;

public sealed class LoginRequestValidatorTests
{
    private readonly LoginRequestValidator _validator = new();

    private string[] FailedFields(string? email, string? password) =>
        [.. _validator.Validate(new LoginRequest(email, password)).Errors.Select(error => error.PropertyName).Distinct()];

    [Fact]
    [Trait("AC", "US-5/S4")]
    public void Validate_EmailAndPassword_Passes()
    {
        FailedFields("anna.k@example.com", "Sunny-Meadow-42").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "US-5/S4")]
    public void Validate_MissingEmail_FailsOnEmail(string? email)
    {
        FailedFields(email, "Sunny-Meadow-42").ShouldBe([nameof(LoginRequest.Email)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [Trait("AC", "US-5/S4")]
    public void Validate_MissingPassword_FailsOnPassword(string? password)
    {
        FailedFields("anna.k@example.com", password).ShouldBe([nameof(LoginRequest.Password)]);
    }

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [Trait("AC", "US-5/S4")]
    public void Validate_PasswordLength_IsLimitedTo128(int length, bool valid)
    {
        FailedFields("anna.k@example.com", new string('x', length)).Length.ShouldBe(valid ? 0 : 1);
    }

    [Theory]
    [InlineData(254, true)]
    [InlineData(255, false)]
    [Trait("AC", "US-5/S4")]
    public void Validate_EmailLength_IsLimitedTo254(int length, bool valid)
    {
        FailedFields(new string('a', length), "Sunny-Meadow-42").ShouldBe(valid ? [] : [nameof(LoginRequest.Email)]);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("nobody@example.com")]
    [Trait("AC", "US-5/S4")]
    public void Validate_AnyNonEmptyEmailText_IsNotJudgedSoNothingHintsAtAccounts(string email)
    {
        FailedFields(email, "whatever-password").ShouldBeEmpty();
    }
}
