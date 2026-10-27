using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Account;

namespace AIAnimalFind.Web.UnitTests.Auth.Account;

/// <summary>Every refusal of the account API has one fixed plain-English text; no Auth text can reach the page.</summary>
public sealed class AccountDeletionMessagesTests
{
    private static AccountFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null) => new(status, code, retryAfter, null, null);

    [Theory]
    [InlineData(false, "The password is incorrect.")]
    [InlineData(true, "Type DELETE to confirm.")]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public void Map_400_ReauthenticationFailed_IsAFieldErrorOfTheFieldTheAccountUses(bool word, string text)
    {
        var message = AccountDeletionMessages.Map(Failure(400, "reauthentication-failed"), word).ShouldNotBeNull();

        message.Kind.ShouldBe(AccountMessageKind.FieldError);
        message.Text.ShouldBe(text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("something-else")]
    public void Map_400_OtherCode_IsTheInvalidRequestText(string? code)
    {
        var message = AccountDeletionMessages.Map(Failure(400, code), usesConfirmationWord: false).ShouldNotBeNull();

        message.Kind.ShouldBe(AccountMessageKind.Error);
        message.Text.ShouldBe("That request was not valid. Reload the page and try again.");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public void Map_409_LastAdmin_IsTheStoryTextAndBlocksTheForm()
    {
        var message = AccountDeletionMessages.Map(Failure(409, "last-admin"), usesConfirmationWord: false).ShouldNotBeNull();

        message.Kind.ShouldBe(AccountMessageKind.Blocked);
        message.Text.ShouldBe("You are the last Admin. Make another user an Admin first.");
    }

    [Theory]
    [InlineData("role-change-in-progress")]
    [InlineData(null)]
    [InlineData("something-else")]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public void Map_409_OtherCodes_AreTheTryAgainText(string? code)
    {
        var message = AccountDeletionMessages.Map(Failure(409, code), usesConfirmationWord: false).ShouldNotBeNull();

        message.Kind.ShouldBe(AccountMessageKind.Error);
        message.Text.ShouldBe("Could not delete right now. Try again.");
    }

    [Theory]
    [InlineData(900, "Too many attempts. Try again in 15 minutes.")]
    [InlineData(60, "Too many attempts. Try again in 60 seconds.")]
    [InlineData(901, "Too many attempts. Try again in 16 minutes.")]
    [InlineData(120, "Too many attempts. Try again in 120 seconds.")]
    [InlineData(121, "Too many attempts. Try again in 3 minutes.")]
    [InlineData(1, "Too many attempts. Try again in 1 second.")]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public void Map_429_WritesTheWaitInWords(int seconds, string text)
    {
        var message = AccountDeletionMessages.Map(Failure(429, "reauthentication-locked", TimeSpan.FromSeconds(seconds)), usesConfirmationWord: false).ShouldNotBeNull();

        message.Kind.ShouldBe(AccountMessageKind.Error);
        message.Text.ShouldBe(text);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public void Map_429_WithoutAWait_SaysTryAgainLater()
    {
        AccountDeletionMessages.Map(Failure(429), usesConfirmationWord: false)!.Text.ShouldBe("Too many attempts. Try again later.");
    }

    [Theory]
    [InlineData(401)]
    [InlineData(410)]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public void Map_401And410_AreNotMapped_ThePageOwnsThoseFlows(int status)
    {
        AccountDeletionMessages.Map(Failure(status, "account-deleted"), usesConfirmationWord: false).ShouldBeNull();
    }

    [Theory]
    [InlineData(413)]
    [InlineData(415)]
    public void Map_BodyProblems_AreTheInvalidRequestText(int status)
    {
        AccountDeletionMessages.Map(Failure(status), usesConfirmationWord: false)!.Text.ShouldBe("That request was not valid. Reload the page and try again.");
    }

    [Theory]
    [InlineData(404)]
    [InlineData(418)]
    [InlineData(500)]
    public void Map_AnythingElse_IsTheTryAgainText(int status)
    {
        AccountDeletionMessages.Map(Failure(status), usesConfirmationWord: false)!.Text.ShouldBe("Could not delete right now. Try again.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public void Map_Unavailable_IsTheTryAgainText(int reasonNumber)
    {
        var message = AccountDeletionMessages.Map(AccountFailure.Unavailable((AccountUnavailableReason)reasonNumber), usesConfirmationWord: false).ShouldNotBeNull();

        message.Kind.ShouldBe(AccountMessageKind.Error);
        message.Text.ShouldBe(UiText.AccountDeleteTryAgain);
    }

    [Fact]
    public void Map_IsPureText_NoTraceIdOrCodeLeaksIntoAMessage()
    {
        var failure = new AccountFailure(409, "last-admin", null, "00-trace-id-123", null);

        AccountDeletionMessages.Map(failure, usesConfirmationWord: false)!.Text.ShouldNotContain("trace");
        AccountDeletionMessages.Map(failure, usesConfirmationWord: false)!.Text.ShouldNotContain("last-admin");
    }
}
