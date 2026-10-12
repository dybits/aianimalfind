using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class CredentialsValidatorTests
{
    private const string GoodEmail = "anna.k@example.com";
    private const string GoodPassword = "Sunny-Meadow-42";

    private static string LongEmail(int length) => new string('a', length - "@example.com".Length) + "@example.com";

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public void ValidateRegistration_ValidInput_HasNoErrors()
    {
        CredentialsValidator.ValidateRegistration(GoodEmail, GoodPassword).ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData(null, "Enter your email address.")]
    [InlineData("", "Enter your email address.")]
    [InlineData("   ", "Enter your email address.")]
    [InlineData("anna.k@", "Enter a valid email address.")]
    [InlineData("anna.k", "Enter a valid email address.")]
    [InlineData("@example.com", "Enter a valid email address.")]
    [InlineData("a@b", "Enter a valid email address.")]
    [InlineData("a@@example.com", "Enter a valid email address.")]
    [InlineData("a@.example.com", "Enter a valid email address.")]
    [InlineData("a@example..com", "Enter a valid email address.")]
    [InlineData("a@[127.0.0.1]", "Enter a valid email address.")]
    [InlineData("a@127.0.0.1", "Enter a valid email address.")]
    [InlineData("Anna <anna@example.com>", "Enter a valid email address.")]
    [InlineData("an​na@example.com", "Enter a valid email address.")]
    [InlineData("an na@example.com", "Enter a valid email address.")]
    public void ValidateRegistration_EmailRows_GiveTheStoryMessageOnTheEmailField(string? email, string message)
    {
        var errors = CredentialsValidator.ValidateRegistration(email, GoodPassword);

        errors.ShouldContainKeyAndValue("email", message);
        errors.ShouldNotContainKey("password");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData(254, false)]
    [InlineData(255, true)]
    public void ValidateRegistration_EmailLength_Boundary254(int length, bool tooLong)
    {
        var errors = CredentialsValidator.ValidateRegistration(LongEmail(length), GoodPassword);

        if (tooLong)
        {
            errors.ShouldContainKeyAndValue("email", "Email must be at most 254 characters.");
        }
        else
        {
            errors.ShouldNotContainKey("email");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_TwoHundredFiftyFiveCharactersWithoutAt_ReportsLengthNotFormat()
    {
        var errors = CredentialsValidator.ValidateRegistration(new string('a', 255), GoodPassword);

        errors["email"].ShouldBe(UiText.EmailTooLong);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData(null, "Enter your password.")]
    [InlineData("", "Enter your password.")]
    [InlineData("Short1", "Password must be at least 10 characters.")]
    [InlineData("onlylettersnodigit", "Password needs at least one digit.")]
    [InlineData("1234567890123", "Password needs at least one letter.")]
    [InlineData("anna.k@example.com", "Password must not be the same as your email.")]
    [InlineData("  ANNA.K@example.com ", "Password must not be the same as your email.")]
    public void ValidateRegistration_PasswordRows_GiveTheStoryMessageOnThePasswordField(string? password, string message)
    {
        var errors = CredentialsValidator.ValidateRegistration(GoodEmail, password);

        errors.ShouldContainKeyAndValue("password", message);
        errors.ShouldNotContainKey("email");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void ValidateRegistration_PasswordLength_Boundaries(int length, bool valid)
    {
        var password = "a1" + new string('x', length - 2);

        var errors = CredentialsValidator.ValidateRegistration(GoodEmail, password);

        if (valid)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors["password"].ShouldBe(length < 10 ? UiText.PasswordTooShort : UiText.PasswordTooLong);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_UnicodeLetterAndAsciiDigit_IsAccepted()
    {
        CredentialsValidator.ValidateRegistration(GoodEmail, "Привет-мир-7").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_NonAsciiDigitsOnly_AreNotDigits()
    {
        // Arabic-Indic digits are not 0-9: Auth requires an ASCII digit.
        CredentialsValidator.ValidateRegistration(GoodEmail, "abcdefghij٣").ShouldContainKeyAndValue("password", UiText.PasswordNeedsDigit);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_BothFieldsInvalid_ReportsBoth()
    {
        var errors = CredentialsValidator.ValidateRegistration("anna.k@", "Short1");

        errors.Count.ShouldBe(2);
        errors["email"].ShouldBe(UiText.EmailInvalid);
        errors["password"].ShouldBe(UiText.PasswordTooShort);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_EmailWithOuterWhitespace_IsTrimmedBeforeTheChecks()
    {
        CredentialsValidator.ValidateRegistration("  anna.k@example.com  ", GoodPassword).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_LoneSurrogateEmail_IsInvalidNotACrash()
    {
        CredentialsValidator.ValidateRegistration("a\uD800@example.com", GoodPassword).ShouldContainKeyAndValue("email", UiText.EmailInvalid);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S4")]
    [InlineData(null, GoodPassword, "email", "Enter your email address.")]
    [InlineData("", GoodPassword, "email", "Enter your email address.")]
    [InlineData(GoodEmail, null, "password", "Enter your password.")]
    [InlineData(GoodEmail, "", "password", "Enter your password.")]
    public void ValidateLogin_EmptyFields_GiveFieldMessages(string? email, string? password, string field, string message)
    {
        CredentialsValidator.ValidateLogin(email, password).ShouldContainKeyAndValue(field, message);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S4")]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void ValidateLogin_PasswordLength_Boundary128(int length, bool valid)
    {
        var errors = CredentialsValidator.ValidateLogin(GoodEmail, new string('p', length));

        if (valid)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors.ShouldContainKeyAndValue("password", "Password must be at most 128 characters.");
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S4")]
    [InlineData(254, true)]
    [InlineData(255, false)]
    public void ValidateLogin_EmailLength_Boundary254(int length, bool valid)
    {
        var errors = CredentialsValidator.ValidateLogin(LongEmail(length), GoodPassword);

        if (valid)
        {
            errors.ShouldBeEmpty();
        }
        else
        {
            errors.ShouldContainKeyAndValue("email", UiText.EmailTooLong);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S4")]
    public void ValidateLogin_PaddedEmail_IsMeasuredTrimmed()
    {
        CredentialsValidator.ValidateLogin("  " + LongEmail(254) + "  ", GoodPassword).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S4")]
    public void ValidateLogin_WeakButPresentPassword_IsNotJudged()
    {
        // Login must not apply the registration rules (an old or odd password still reaches Auth).
        CredentialsValidator.ValidateLogin("not-an-address", "x").ShouldBeEmpty();
    }
}
