using System.Security.Claims;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Features;

/// <summary>
/// The user journeys of the story, run through the real handlers and services over the in-memory store and repository:
/// register, login, who-am-I, refresh with rotation and reuse detection, logout, expiry and the session cap.
/// </summary>
public sealed class AuthFlowTests : IDisposable
{
    private const string Anna = "anna.k@example.com";
    private const string Ben = "ben@example.com";

    private readonly AuthFlowFixture _flow = new();

    public void Dispose() => _flow.Dispose();

    private static ClaimsPrincipal PrincipalOf(TokenResponse tokens)
    {
        var jwt = new JsonWebToken(tokens.AccessToken);
        return new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", jwt.Subject), new Claim("email", Anna)], "Bearer"));
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task RoundTrip_RegisterLoginMe_ReturnsTheRegisteredAccount()
    {
        await _flow.RegisterAsync(Anna);
        var tokens = await _flow.LoginAsync(Anna);

        var me = (await _flow.Me.HandleAsync(PrincipalOf(tokens), TestContext.Current.CancellationToken)).Result
            .ShouldBeOfType<Ok<MeResponse>>().Value.ShouldNotBeNull();

        me.Email.ShouldBe(Anna);
        me.Roles.ShouldBe(["User"]);
        me.Id.ToString("D").ShouldBe(new JsonWebToken(tokens.AccessToken).Subject);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Refresh_ValidToken_IssuesANewPairAndTheOldTokenStopsWorking()
    {
        await _flow.RegisterAsync(Anna);
        var first = await _flow.LoginAsync(Anna);

        var second = await _flow.RefreshAsync(first.RefreshToken);

        second.RefreshToken.ShouldNotBe(first.RefreshToken);
        second.AccessToken.ShouldNotBe(first.AccessToken);
        second.ExpiresIn.ShouldBe(900);
        (await _flow.RefreshStatusAsync(first.RefreshToken)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Refresh_ReusedToken_RevokesTheWholeChainIncludingTheNewestToken()
    {
        await _flow.RegisterAsync(Anna);
        var r1 = await _flow.LoginAsync(Anna);
        var r2 = await _flow.RefreshAsync(r1.RefreshToken);

        (await _flow.RefreshStatusAsync(r1.RefreshToken)).ShouldBe(401);

        (await _flow.RefreshStatusAsync(r2.RefreshToken)).ShouldBe(401);
        _flow.Sessions.Sessions.ShouldHaveSingleItem().RevocationReason.ShouldBe(RevocationReason.ReuseDetected);
        _flow.Audit.AuditRecords.ShouldContain(record => record.Id.Id == 1203);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Refresh_TwoLogins_AreIndependentChains()
    {
        await _flow.RegisterAsync(Anna);
        var phone = await _flow.LoginAsync(Anna);
        var laptop = await _flow.LoginAsync(Anna);

        await _flow.RefreshAsync(phone.RefreshToken);

        (await _flow.RefreshStatusAsync(laptop.RefreshToken)).ShouldBe(200);
        _flow.Sessions.Sessions.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task Refresh_FourteenDaysAfterLogin_Returns401AndOneSecondEarlierSucceeds()
    {
        await _flow.RegisterAsync(Anna);
        var tokens = await _flow.LoginAsync(Anna);
        var other = await _flow.LoginAsync(Anna);

        _flow.Time.Advance(TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1));
        (await _flow.RefreshStatusAsync(tokens.RefreshToken)).ShouldBe(200);

        _flow.Time.Advance(TimeSpan.FromSeconds(1));
        (await _flow.RefreshStatusAsync(other.RefreshToken)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task Refresh_AfterSeveralRotations_DoesNotExtendTheAbsoluteExpiry()
    {
        await _flow.RegisterAsync(Anna);
        var tokens = await _flow.LoginAsync(Anna);

        for (var day = 0; day < 13; day++)
        {
            _flow.Time.Advance(TimeSpan.FromDays(1));
            tokens = await _flow.RefreshAsync(tokens.RefreshToken);
        }

        tokens.RefreshTokenExpiresIn.ShouldBe(24 * 3600);
        _flow.Time.Advance(TimeSpan.FromDays(1));
        (await _flow.RefreshStatusAsync(tokens.RefreshToken)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-8/S4")]
    public async Task Logout_OwnRefreshToken_Returns204AndTheTokenCanNoLongerBeExchanged()
    {
        await _flow.RegisterAsync(Anna);
        var tokens = await _flow.LoginAsync(Anna);

        var result = await _flow.Logout.HandleAsync(new LogoutRequest(tokens.RefreshToken), PrincipalOf(tokens), TestContext.Current.CancellationToken);

        result.StatusCode.ShouldBe(204);
        (await _flow.RefreshStatusAsync(tokens.RefreshToken)).ShouldBe(401);
        _flow.Sessions.Sessions.ShouldHaveSingleItem().RevocationReason.ShouldBe(RevocationReason.Logout);
    }

    [Fact]
    [Trait("AC", "US-8/S4")]
    public async Task Logout_Twice_IsIdempotent()
    {
        await _flow.RegisterAsync(Anna);
        var tokens = await _flow.LoginAsync(Anna);

        await _flow.Logout.HandleAsync(new LogoutRequest(tokens.RefreshToken), PrincipalOf(tokens), TestContext.Current.CancellationToken);
        var again = await _flow.Logout.HandleAsync(new LogoutRequest(tokens.RefreshToken), PrincipalOf(tokens), TestContext.Current.CancellationToken);

        again.StatusCode.ShouldBe(204);
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Logout_AnotherUsersRefreshToken_Returns204ButRevokesNothing()
    {
        await _flow.RegisterAsync(Anna);
        await _flow.RegisterAsync(Ben);
        var annas = await _flow.LoginAsync(Anna);
        var bens = await _flow.LoginAsync(Ben);

        var result = await _flow.Logout.HandleAsync(new LogoutRequest(annas.RefreshToken), PrincipalOf(bens), TestContext.Current.CancellationToken);

        result.StatusCode.ShouldBe(204);
        (await _flow.RefreshStatusAsync(annas.RefreshToken)).ShouldBe(200);
        _flow.Sessions.Sessions.ShouldAllBe(session => session.RevokedAt == null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("random-garbage")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [Trait("AC", "US-8/S5")]
    public async Task RefreshAndLogout_UnknownOrMalformedToken_Return401AndSilent204(string token)
    {
        await _flow.RegisterAsync(Anna);
        var tokens = await _flow.LoginAsync(Anna);

        (await _flow.RefreshStatusAsync(token)).ShouldBe(401);
        var logout = await _flow.Logout.HandleAsync(new LogoutRequest(token), PrincipalOf(tokens), TestContext.Current.CancellationToken);

        logout.StatusCode.ShouldBe(204);
        _flow.Sessions.Sessions.ShouldAllBe(session => session.RevokedAt == null);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Login_ElevenTimes_RevokesTheOldestSessionOnly()
    {
        await _flow.RegisterAsync(Anna);
        var all = new List<TokenResponse>();
        for (var login = 0; login < 11; login++)
        {
            _flow.Time.Advance(TimeSpan.FromMinutes(1));
            all.Add(await _flow.LoginAsync(Anna));
        }

        (await _flow.RefreshStatusAsync(all[0].RefreshToken)).ShouldBe(401);
        (await _flow.RefreshStatusAsync(all[1].RefreshToken)).ShouldBe(200);
        (await _flow.RefreshStatusAsync(all[10].RefreshToken)).ShouldBe(200);
        _flow.Sessions.Sessions.Single(session => session.RevokedAt is not null).RevocationReason.ShouldBe(RevocationReason.SessionLimit);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public async Task Login_AfterAnOldSessionExpiredMoreThanADayAgo_DeletesIt()
    {
        await _flow.RegisterAsync(Anna);
        await _flow.LoginAsync(Anna);

        _flow.Time.Advance(TimeSpan.FromDays(16));
        await _flow.LoginAsync(Anna);

        _flow.Sessions.Sessions.ShouldHaveSingleItem();
        _flow.Sessions.Tokens.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "US-8/S7")]
    public async Task Tokens_AfterLoginAndRefresh_AreStoredOnlyAsHashes()
    {
        await _flow.RegisterAsync(Anna);
        var first = await _flow.LoginAsync(Anna);
        var second = await _flow.RefreshAsync(first.RefreshToken);

        _flow.Sessions.Tokens.Count.ShouldBe(2);
        foreach (var stored in _flow.Sessions.Tokens)
        {
            stored.TokenHash.Length.ShouldBe(32);
            var asText = Convert.ToBase64String(stored.TokenHash);
            asText.ShouldNotBe(first.RefreshToken);
            asText.ShouldNotBe(second.RefreshToken);
        }
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Refresh_ConsumedTokenFlag_IsSetOnTheExchangedTokenOnly()
    {
        await _flow.RegisterAsync(Anna);
        var first = await _flow.LoginAsync(Anna);
        await _flow.RefreshAsync(first.RefreshToken);

        var consumed = _flow.Sessions.Tokens.Where(token => token.ConsumedAt is not null).ToList();

        consumed.ShouldHaveSingleItem().ConsumedAt.ShouldBe(AuthFlowFixture.Start);
    }
}
