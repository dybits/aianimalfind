using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Users;

namespace AIAnimalFind.Web.UnitTests.Auth.Users;

/// <summary>Every refusal of the role API has one plain-English text; no Auth text can reach the page.</summary>
public sealed class RoleAdminMessagesTests
{
    private static UsersFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null) => new(status, code, retryAfter, null, null);

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S5")]
    [Trait("AC", "FEAT-009/US-1/S7")]
    [InlineData("last-admin", "The last Admin cannot be removed.")]
    [InlineData("role-not-eligible", "Cannot be promoted: the email has not been verified with Google. The user must sign in with Google once.")]
    [InlineData("role-change-in-progress", "Another role change is in progress. Try again.")]
    public void Map_409_KnownCodes_HaveTheirText_AndReloadTheList(string code, string text)
    {
        foreach (var operation in new[] { RoleAdminOperation.Grant, RoleAdminOperation.Revoke })
        {
            var message = RoleAdminMessages.Map(Failure(409, code), operation).ShouldNotBeNull();

            message.Kind.ShouldBe(AdminMessageKind.Error);
            message.Text.ShouldBe(text);
            message.ReloadList.ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("something-else")]
    public void Map_409_UnknownCode_IsTheGenericUnavailableText(string? code)
    {
        var message = RoleAdminMessages.Map(Failure(409, code), RoleAdminOperation.Grant).ShouldNotBeNull();

        message.Text.ShouldBe("Temporarily unavailable, try again.");
        message.ReloadList.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S12")]
    [InlineData(401)]
    [InlineData(403)]
    public void Map_401And403_AreNotMapped_TheNavigationOwnsThem(int status)
    {
        foreach (var operation in Enum.GetValues<RoleAdminOperation>())
        {
            RoleAdminMessages.Map(Failure(status), operation).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Map_404_OnAChange_SaysTheUserIsGone_AndReloads(int operation)
    {
        var message = RoleAdminMessages.Map(Failure(404), (RoleAdminOperation)operation).ShouldNotBeNull();

        message.Text.ShouldBe("That user no longer exists.");
        message.ReloadList.ShouldBeTrue();
    }

    [Fact]
    public void Map_404_OnTheList_IsUnavailable()
    {
        RoleAdminMessages.Map(Failure(404), RoleAdminOperation.List).ShouldNotBeNull().Text.ShouldBe("Temporarily unavailable, try again.");
    }

    [Fact]
    public void Map_400_OnTheList_IsTheGenericSearchText()
    {
        RoleAdminMessages.Map(Failure(400), RoleAdminOperation.List).ShouldNotBeNull().Text.ShouldBe("Check the search and try again");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Map_400_OnAChange_IsNotValid(int operation)
    {
        RoleAdminMessages.Map(Failure(400), (RoleAdminOperation)operation).ShouldNotBeNull().Text.ShouldBe("That request was not valid");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public void Map_429_WithoutRetryAfter_IsTheShortText()
    {
        var message = RoleAdminMessages.Map(Failure(429), RoleAdminOperation.List).ShouldNotBeNull();

        message.Text.ShouldBe("Too many requests, wait a moment.");
        message.Kind.ShouldBe(AdminMessageKind.Error);
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S13")]
    [InlineData(1, "Too many requests, wait a moment. Try again in 1 second.")]
    [InlineData(17, "Too many requests, wait a moment. Try again in 17 seconds.")]
    [InlineData(120, "Too many requests, wait a moment. Try again in 120 seconds.")]
    [InlineData(121, "Too many requests, wait a moment. Try again in 120 seconds.")]
    [InlineData(86_400, "Too many requests, wait a moment. Try again in 120 seconds.")]
    public void Map_429_WithRetryAfter_ShowsTheSecondsCappedAt120(int seconds, string text)
    {
        RoleAdminMessages.Map(Failure(429, retryAfter: TimeSpan.FromSeconds(seconds)), RoleAdminOperation.Revoke).ShouldNotBeNull().Text.ShouldBe(text);
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S13")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Map_NoUsableAnswer_IsTheUnavailableText(int reason)
    {
        var message = RoleAdminMessages.Map(UsersFailure.Unavailable((UsersUnavailableReason)reason, 503, "00-abc"), RoleAdminOperation.List).ShouldNotBeNull();

        message.Text.ShouldBe("Temporarily unavailable, try again.");
        message.Text.ShouldNotContain("00-abc");
    }

    [Theory]
    [InlineData(410)]
    [InlineData(418)]
    public void Map_AnyOtherStatus_IsTheUnavailableText(int status)
    {
        RoleAdminMessages.Map(Failure(status), RoleAdminOperation.Grant).ShouldNotBeNull().Text.ShouldBe("Temporarily unavailable, try again.");
    }

    [Fact]
    public void Map_NullFailure_Throws()
    {
        Should.Throw<ArgumentNullException>(() => RoleAdminMessages.Map(null!, RoleAdminOperation.List));
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public void GrantSucceeded_NamesTheRoleAndTheEmail_AndTheFifteenMinuteNote()
    {
        var message = RoleAdminMessages.GrantSucceeded("anna.k@gmail.com", "Moderator");

        message.Kind.ShouldBe(AdminMessageKind.Success);
        message.Text.ShouldBe("Moderator granted to anna.k@gmail.com. They will see it at their next sign-in or session refresh (within 15 minutes at most).");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void GrantSucceeded_WithoutAnEmail_UsesTheUser(string? email)
    {
        RoleAdminMessages.GrantSucceeded(email, "Admin").Text.ShouldStartWith("Admin granted to the user. ");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S3")]
    [Trait("AC", "FEAT-009/US-1/S8")]
    public void RevokeSucceeded_IsNeutral_SoARepeatedRevokeReadsTheSame()
    {
        var message = RoleAdminMessages.RevokeSucceeded("anna.k@gmail.com", "Moderator");

        message.Kind.ShouldBe(AdminMessageKind.Success);
        message.Text.ShouldBe("anna.k@gmail.com no longer has Moderator. Their sessions were ended if they held it.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void RevokeSucceeded_WithoutAnEmail_UsesTheUser(string? email)
    {
        RoleAdminMessages.RevokeSucceeded(email, "Admin").Text.ShouldBe("The user no longer has Admin. Their sessions were ended if they held it.");
    }

    [Fact]
    public void UiText_Helpers_AreStable()
    {
        UiText.UsersActionLabel("grant", "Moderator").ShouldBe("Grant Moderator");
        UiText.UsersActionLabel("revoke", "Admin").ShouldBe("Revoke Admin");
        UiText.UsersConfirmQuestion("grant", "Moderator", "a@x.com").ShouldBe("Grant Moderator to a@x.com?");
        UiText.UsersConfirmQuestion("revoke", "Admin", "a@x.com").ShouldBe("Revoke Admin from a@x.com?");
        UiText.UsersTotal(1).ShouldBe("1 user");
        UiText.UsersTotal(0).ShouldBe("0 users");
        UiText.UsersTotal(2).ShouldBe("2 users");
    }
}
