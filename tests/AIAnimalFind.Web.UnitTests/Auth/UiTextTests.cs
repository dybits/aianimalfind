using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>The approved wording of the story, one row per text. Changing a text is a deliberate edit of this table.</summary>
public sealed class UiTextTests
{
    public static TheoryData<string, string> ApprovedTexts => new()
    {
        { UiText.EmailRequired, "Enter your email address." },
        { UiText.EmailInvalid, "Enter a valid email address." },
        { UiText.EmailTooLong, "Email must be at most 254 characters." },
        { UiText.PasswordRequired, "Enter your password." },
        { UiText.PasswordTooShort, "Password must be at least 10 characters." },
        { UiText.PasswordNeedsDigit, "Password needs at least one digit." },
        { UiText.PasswordNeedsLetter, "Password needs at least one letter." },
        { UiText.PasswordTooLong, "Password must be at most 128 characters." },
        { UiText.PasswordSameAsEmail, "Password must not be the same as your email." },
        { UiText.PasswordRules, "10 to 128 characters, at least one letter and one digit, must not be the same as your email" },
        { UiText.InvalidCredentials, "Invalid email or password." },
        { UiText.AccountExists, "An account with this email already exists." },
        { UiText.AccountCreatedPleaseSignIn, "Your account was created. Please sign in." },
        { UiText.BadRequest, "We could not read your request. Please try again." },
        { UiText.ReloadAndTryAgain, "Something went wrong. Please reload the page and try again." },
        { UiText.Unavailable, "Sign-in is temporarily unavailable. Please try again in a moment." },
        { UiText.ThrottledWithoutWait, "Too many attempts. Please wait a minute and try again." },
        { UiText.SignUpThrottled("30 minutes"), "Too many sign-up attempts. Try again in 30 minutes." },
        { UiText.Throttled("45 seconds"), "Too many attempts. Try again in 45 seconds." },
    };

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [MemberData(nameof(ApprovedTexts))]
    public void Text_MatchesTheApprovedWording(string actual, string approved)
    {
        actual.ShouldBe(approved);
    }
}
