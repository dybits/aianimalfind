using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Auth.UnitTests.Identity;

public sealed class PasswordPolicyValidatorTests
{
    private const string Email = "anna.k@example.com";

    private static Task<IdentityResult> ValidateAsync(string? password, string email = Email)
    {
        var user = new AppUser { Email = email, UserName = email };
        return new PasswordPolicyValidator().ValidateAsync(null!, user, password);
    }

    private static string[] Codes(IdentityResult result) => [.. result.Errors.Select(error => error.Code)];

    [Theory]
    [InlineData("Sunny-Meadow-42")]
    [InlineData("пароль-12345")]
    [InlineData("1234567890a")]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_ValidPassword_Succeeds(string password)
    {
        var result = await ValidateAsync(password);

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_NoDigit_FailsWithRequiresDigit()
    {
        var result = await ValidateAsync("onlyletternodigit");

        Codes(result).ShouldBe([PasswordPolicyValidator.RequiresDigitCode]);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_NoLetter_FailsWithRequiresLetter()
    {
        var result = await ValidateAsync("1234567890123");

        Codes(result).ShouldBe([PasswordPolicyValidator.RequiresLetterCode]);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_NonAsciiDigitsOnly_DoesNotCountAsDigit()
    {
        // Arabic-Indic digits are Unicode digits but not 0-9.
        var result = await ValidateAsync("lettersonly٣٣");

        Codes(result).ShouldBe([PasswordPolicyValidator.RequiresDigitCode]);
    }

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_LengthBoundary_OnlyAboveMaximumFails(int length, bool expectedSuccess)
    {
        var password = "a1" + new string('x', length - 2);

        var result = await ValidateAsync(password);

        result.Succeeded.ShouldBe(expectedSuccess);
        if (!expectedSuccess)
        {
            Codes(result).ShouldBe([PasswordPolicyValidator.TooLongCode]);
        }
    }

    [Theory]
    [InlineData("anna.k@example.com")]
    [InlineData("ANNA.K@Example.com")]
    [InlineData("  anna.k@example.com  ")]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_PasswordEqualsEmail_FailsWithSameAsEmail(string password)
    {
        var result = await ValidateAsync(password);

        Codes(result).ShouldContain(PasswordPolicyValidator.SameAsEmailCode);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_NullPassword_Fails()
    {
        var result = await ValidateAsync(null);

        result.Succeeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task ValidateAsync_SeveralViolations_ReportsEachOnce()
    {
        var result = await ValidateAsync("!!!!!!!!!!");

        Codes(result).ShouldBe([PasswordPolicyValidator.RequiresLetterCode, PasswordPolicyValidator.RequiresDigitCode], ignoreOrder: true);
    }
}
