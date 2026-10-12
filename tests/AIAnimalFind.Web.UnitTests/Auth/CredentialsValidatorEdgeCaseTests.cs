using System.Globalization;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases for the US-1 / US-2 input rules: whitespace, Unicode digits and letters, width forms, locale, UTF-16 length.</summary>
public sealed class CredentialsValidatorEdgeCaseTests
{
    private const string GoodEmail = "anna.k@example.com";
    private const string GoodPassword = "Sunny-Meadow-42";

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData("          ")]
    [InlineData("\t\t\t\t\t\t\t\t\t\t\t\t")]
    [InlineData("          ")]
    public void ValidateRegistration_WhitespaceOnlyPassword_IsTreatedAsMissing(string password)
    {
        CredentialsValidator.ValidateRegistration(GoodEmail, password).ShouldContainKeyAndValue("password", UiText.PasswordRequired);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S4")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void ValidateLogin_WhitespaceOnlyPassword_IsTreatedAsMissingWithoutACallToAuth(string password)
    {
        CredentialsValidator.ValidateLogin(GoodEmail, password).ShouldContainKeyAndValue("password", UiText.PasswordRequired);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData("password٣٤٥٦٧٨", "Arabic-Indic digits are not 0-9")]
    [InlineData("ａｂｃｄｅｆｇｈ１２", "full-width digits are not 0-9")]
    [InlineData("password²³¹½¼", "superscripts are not digits")]
    public void ValidateRegistration_NonAsciiDigits_DoNotCountAsADigit(string password, string because)
    {
        CredentialsValidator.ValidateRegistration(GoodEmail, password).ShouldContainKeyAndValue("password", UiText.PasswordNeedsDigit, because);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_PasswordIsTheEmailInFullWidthForm_IsTheSameAsTheEmail()
    {
        // NFKC makes these equal, and Auth compares after the same normalisation.
        const string fullWidth = "ａｎｎａ.ｋ@ｅｘａｍｐｌｅ.ｃｏｍ";

        CredentialsValidator.ValidateRegistration(GoodEmail, fullWidth).ShouldContainKeyAndValue("password", UiText.PasswordSameAsEmail);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_PasswordIsTheEmailInTurkishCulture_IsStillTheSameAsTheEmail()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            // "I".ToLower() is a dotless i under tr-TR; the comparison must not depend on the server culture.
            CredentialsValidator.ValidateRegistration("INFO@EXAMPLE.COM", "info@example.com").ShouldContainKeyAndValue("password", UiText.PasswordSameAsEmail);
            CredentialsValidator.ValidateRegistration("info@example.com", "INFO@EXAMPLE.COM").ShouldContainKeyAndValue("password", UiText.PasswordSameAsEmail);
            CredentialsValidator.ValidateRegistration("INFO@EXAMPLE.COM", GoodPassword).ShouldBeEmpty();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_PasswordLengthIsCountedInUtf16UnitsLikeAuth()
    {
        var eightEmojiWithLetterAndDigit = string.Concat(Enumerable.Repeat("\U0001F600", 8)) + "a1";
        var sixtyFourEmoji = string.Concat(Enumerable.Repeat("\U0001F600", 64));
        var sixtyFiveEmoji = string.Concat(Enumerable.Repeat("\U0001F600", 65));

        eightEmojiWithLetterAndDigit.Length.ShouldBe(18);
        CredentialsValidator.ValidateRegistration(GoodEmail, eightEmojiWithLetterAndDigit).ShouldBeEmpty();
        CredentialsValidator.ValidateRegistration(GoodEmail, sixtyFourEmoji).ShouldContainKeyAndValue("password", UiText.PasswordNeedsLetter);
        CredentialsValidator.ValidateRegistration(GoodEmail, sixtyFiveEmoji).ShouldContainKeyAndValue("password", UiText.PasswordTooLong);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S1")]
    [InlineData("  anna.k@example.com  ")]
    [InlineData("anna+tag@example.co.uk")]
    [InlineData("ANNA.K@EXAMPLE.COM")]
    [InlineData("a@b.co")]
    [InlineData("o'brien@example.ie")]
    public void ValidateRegistration_ReasonableAddresses_AreAccepted(string email)
    {
        CredentialsValidator.ValidateRegistration(email, GoodPassword).ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData("anna@exa‮mple.com")]
    [InlineData("anna@example.com​")]
    [InlineData("anna\u0000@example.com")]
    [InlineData("anna,bob@example.com")]
    [InlineData("anna@example.com, bob@example.com")]
    [InlineData("\"anna k\"@example.com")]
    [InlineData("anna@example.com.")]
    [InlineData("<anna@example.com>")]
    [InlineData("anna@example.com>")]
    [InlineData("anna(comment)@example.com")]
    public void ValidateRegistration_AddressesThatAreNotASingleCleanAddress_AreInvalid(string email)
    {
        var errors = CredentialsValidator.ValidateRegistration(email, GoodPassword);

        errors.ShouldContainKey("email");
        errors["email"].ShouldBe(UiText.EmailInvalid);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public void ValidateRegistration_OnlyTheBadFieldIsReported()
    {
        CredentialsValidator.ValidateRegistration("nope", GoodPassword).Keys.ShouldBe(["email"]);
        CredentialsValidator.ValidateRegistration(GoodEmail, "short1").Keys.ShouldBe(["password"]);
        CredentialsValidator.ValidateLogin("", GoodPassword).Keys.ShouldBe(["email"]);
        CredentialsValidator.ValidateLogin(GoodEmail, "").Keys.ShouldBe(["password"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S4")]
    public void ValidateLogin_WrongFormatEmail_IsLeftToAuthSoNothingRevealsAnAccountRule()
    {
        // Login checks only presence and length: "not-an-email" must reach Auth and come back as the single 401 text.
        CredentialsValidator.ValidateLogin("not-an-email", "x").ShouldBeEmpty();
        CredentialsValidator.ValidateLogin(GoodEmail, "     x").ShouldBeEmpty();
    }
}
