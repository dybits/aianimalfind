using Auth.Api.Features.Register;

namespace Auth.UnitTests.Features.Register;

public sealed class RegisterRequestValidatorTests
{
    private const string ValidEmail = "anna.k@example.com";
    private const string ValidPassword = "Sunny-Meadow-42";

    private readonly RegisterRequestValidator _validator = new();

    /// <summary>Builds an address of exactly <paramref name="length"/> characters (64-character local part, labels of at most 63).</summary>
    private static string AddressOfLength(int length)
    {
        var local = new string('a', 64);
        var remaining = length - local.Length - 1;
        var labels = new List<string>();
        while (remaining > 63)
        {
            labels.Add(new string('b', 60));
            remaining -= 61;
        }

        labels.Add(new string('c', remaining));
        return $"{local}@{string.Join('.', labels)}";
    }

    private string[] FailedFields(string? email, string? password) =>
        [.. _validator.Validate(new RegisterRequest(email, password)).Errors.Select(error => error.PropertyName).Distinct()];

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_ValidRequest_HasNoErrors()
    {
        _validator.Validate(new RegisterRequest(ValidEmail, ValidPassword)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("anna.k@")]
    [InlineData("@example.com")]
    [InlineData("anna.k")]
    [InlineData("anna.k@example")]
    [InlineData("anna.k@.com")]
    [InlineData("anna.k@example..com")]
    [InlineData("anna@@example.com")]
    [InlineData("anna k@example.com")]
    [InlineData("Anna <anna.k@example.com>")]
    [InlineData("\"anna@x\"@example.com")]
    [Trait("AC", "US-4/S4")]
    public void Validate_InvalidEmail_FailsOnEmailOnly(string? email)
    {
        FailedFields(email, ValidPassword).ShouldBe([nameof(RegisterRequest.Email)]);
    }

    [Theory]
    [InlineData("  Anna.K@Example.COM ")]
    [InlineData("o'brien@example.org")]
    [InlineData("anna+pets@example.co.uk")]
    [Trait("AC", "US-4/S2")]
    public void Validate_ValidEmailVariants_Pass(string email)
    {
        FailedFields(email, ValidPassword).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("qa-b-zw\u200B@example.com")]
    [InlineData("qa\u200Dzw@example.com")]
    [InlineData("\u202Eanna@example.com")]
    [InlineData("an\u2066na@example.com")]
    [InlineData("an\u0007na@example.com")]
    [InlineData("a\uD800@example.com")]
    [InlineData("a@[127.0.0.1]")]
    [InlineData("a@[IPv6:::1]")]
    [InlineData("anna@127.0.0.1")]
    [InlineData("anna@10.0.0.1")]
    [Trait("AC", "US-4/S4")]
    public void Validate_InvisibleBidiControlOrIpLiteral_FailsOnEmail(string email)
    {
        FailedFields(email, ValidPassword).ShouldBe([nameof(RegisterRequest.Email)]);
    }

    [Theory]
    [InlineData("\uFF41nna\uFF20example.com")]
    [InlineData("jose\u0301@example.com")]
    [InlineData("\u0430\u043D\u043D\u0430@\u043F\u0440\u0438\u043C\u0435\u0440.\u0440\u0444")]
    [Trait("AC", "US-4/S2")]
    public void Validate_NormalisableOrInternationalAddress_IsCheckedInItsNormalisedForm(string email)
    {
        FailedFields(email, ValidPassword).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_PasswordEqualToTheFullWidthFormOfTheEmail_FailsOnPassword()
    {
        FailedFields("anna.k@example.com", "\uFF41nna.k@example.com").ShouldBe([nameof(RegisterRequest.Password)]);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_EmailOf254Characters_Passes()
    {
        var email = AddressOfLength(254);

        email.Length.ShouldBe(254);
        FailedFields(email, ValidPassword).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_EmailOf255Characters_FailsOnEmail()
    {
        var email = AddressOfLength(255);

        email.Length.ShouldBe(255);
        FailedFields(email, ValidPassword).ShouldBe([nameof(RegisterRequest.Email)]);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_EmailWithSurroundingSpacesAt254AfterTrimming_Passes()
    {
        var email = "  " + AddressOfLength(254) + "  ";

        FailedFields(email, ValidPassword).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Short1")]
    [InlineData("onlyletternodigit")]
    [InlineData("1234567890123")]
    [Trait("AC", "US-4/S4")]
    public void Validate_InvalidPassword_FailsOnPasswordOnly(string? password)
    {
        FailedFields(ValidEmail, password).ShouldBe([nameof(RegisterRequest.Password)]);
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [Trait("AC", "US-4/S4")]
    public void Validate_PasswordLengthBoundaries_AreTenToOneHundredTwentyEightInclusive(int length, bool valid)
    {
        var password = "a1" + new string('x', length - 2);

        FailedFields(ValidEmail, password).Length.ShouldBe(valid ? 0 : 1);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_PasswordWithAUnicodeLetterAndADigit_Passes()
    {
        FailedFields(ValidEmail, "пароль-12345").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("anna.k@example.com")]
    [InlineData("ANNA.K@EXAMPLE.COM")]
    [InlineData("  anna.k@example.com ")]
    [Trait("AC", "US-4/S4")]
    public void Validate_PasswordEqualToTheEmailIgnoringCaseAndSpaces_FailsOnPassword(string password)
    {
        FailedFields(ValidEmail, password).ShouldBe([nameof(RegisterRequest.Password)]);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_BothFieldsInvalid_ListsBoth()
    {
        FailedFields("anna.k@", "short").ShouldBe([nameof(RegisterRequest.Email), nameof(RegisterRequest.Password)], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Validate_ShortPasswordWithoutDigit_ReportsEveryViolationForTheField()
    {
        var messages = _validator.Validate(new RegisterRequest(ValidEmail, "abc")).Errors.Select(error => error.ErrorMessage).ToList();

        messages.ShouldContain("Password must be at least 10 characters.");
        messages.ShouldContain("Password must contain at least one digit.");
    }
}
