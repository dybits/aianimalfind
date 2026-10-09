using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Features;

/// <summary>
/// Login and refresh through the real handlers and the real refresh service: a refresh session is bound to the security
/// stamp of its user (ADR-0010), so a stamp change (Google link, role revoke) ends every session born before it.
/// </summary>
public sealed class StampBindingFlowTests : IDisposable
{
    private const string Email = "anna.k@example.com";

    private readonly AuthFlowFixture _flow = new();

    public StampBindingFlowTests()
    {
        _flow.RegisterAsync(Email).GetAwaiter().GetResult();
    }

    public void Dispose() => _flow.Dispose();

    private AppUser Anna => _flow.Identity.Store.Users.Single();

    private async Task ChangeTheStampAsync() =>
        (await _flow.Identity.UserManager.UpdateSecurityStampAsync(Anna)).Succeeded.ShouldBeTrue();

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    [Trait("AC", "FEAT-003/US-12/S3")]
    public async Task Refresh_AfterTheStampChanged_Returns401AndRevokesTheSessionWithReasonSix()
    {
        var login = await _flow.LoginAsync(Email);
        await ChangeTheStampAsync();

        (await _flow.RefreshStatusAsync(login.RefreshToken)).ShouldBe(401);

        var session = _flow.Sessions.Sessions.ShouldHaveSingleItem();
        session.RevokedAt.ShouldNotBeNull();
        session.RevocationReason.ShouldBe(RevocationReason.SecurityStampChanged);
        _flow.Audit.AuditRecords[^1].Message.ShouldContain("Reason=SecurityStampChanged");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Refresh_AfterTheStampChanged_TheConsumedStateOfTheTokenIsUntouched()
    {
        var login = await _flow.LoginAsync(Email);
        await ChangeTheStampAsync();

        await _flow.RefreshStatusAsync(login.RefreshToken);

        _flow.Sessions.Tokens.ShouldHaveSingleItem().ConsumedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Refresh_AfterTheStampChanged_EverySessionOfTheUserIsRejected()
    {
        var phone = await _flow.LoginAsync(Email);
        var laptop = await _flow.LoginAsync(Email);
        await ChangeTheStampAsync();

        (await _flow.RefreshStatusAsync(phone.RefreshToken)).ShouldBe(401);
        (await _flow.RefreshStatusAsync(laptop.RefreshToken)).ShouldBe(401);

        _flow.Sessions.Sessions.ShouldAllBe(session => session.RevocationReason == RevocationReason.SecurityStampChanged);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Login_AfterTheStampChanged_GetsAWorkingSessionBoundToTheNewStamp()
    {
        var before = await _flow.LoginAsync(Email);
        await ChangeTheStampAsync();

        var after = await _flow.LoginAsync(Email);
        var refreshed = await _flow.RefreshAsync(after.RefreshToken);

        (await _flow.RefreshStatusAsync(before.RefreshToken)).ShouldBe(401);
        refreshed.AccessToken.ShouldNotBeNullOrEmpty();
        _flow.Sessions.Sessions.Count(session => session.RevokedAt is null).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public async Task Refresh_WithAnUnchangedStamp_KeepsRotatingAndASecondRotationStillWorks()
    {
        var login = await _flow.LoginAsync(Email);

        var second = await _flow.RefreshAsync(login.RefreshToken);
        var third = await _flow.RefreshAsync(second.RefreshToken);

        third.RefreshToken.ShouldNotBe(second.RefreshToken);
        _flow.Sessions.Sessions.ShouldHaveSingleItem().RevokedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S3")]
    public async Task Refresh_AfterARoleWasAddedWithoutTheStampChanging_StillWorksAndCarriesTheNewRole()
    {
        var login = await _flow.LoginAsync(Email);
        (await _flow.Identity.UserManager.AddToRoleAsync(Anna, RoleNames.Moderator)).Succeeded.ShouldBeTrue();

        var refreshed = await _flow.RefreshAsync(login.RefreshToken);

        new JsonWebToken(refreshed.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value)
            .ShouldBe(["User", "Moderator"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Refresh_UserDeletedInTheMeantime_Returns401()
    {
        var login = await _flow.LoginAsync(Email);
        (await _flow.Identity.UserManager.DeleteAsync(Anna)).Succeeded.ShouldBeTrue();

        (await _flow.RefreshStatusAsync(login.RefreshToken)).ShouldBe(401);

        _flow.Audit.AuditRecords[^1].Message.ShouldContain("Reason=UserNotFound");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Refresh_ReuseOfAnOldTokenAfterTheStampChanged_IsStillJustA401()
    {
        var login = await _flow.LoginAsync(Email);
        var second = await _flow.RefreshAsync(login.RefreshToken);
        await ChangeTheStampAsync();

        (await _flow.RefreshStatusAsync(login.RefreshToken)).ShouldBe(401);
        (await _flow.RefreshStatusAsync(second.RefreshToken)).ShouldBe(401);
    }
}
