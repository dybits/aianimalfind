using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>The sentence about the days left (FEAT-040, 02-architecture 2.7) and the claim that carries the moment, never the number.</summary>
public sealed class RemovalNoticeTests
{
    private static readonly DateTimeOffset _due = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _id = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private static string? At(TimeSpan left) => RemovalNotice.For(_due, _due - left);

    private static string Days(int n) => $"Account will be deleted in {n} days (after 24 December 2026, 12:00 UTC) unless you verify your e-mail.";

    private const string LastDay = "Less than a day left: account will be deleted after 24 December 2026, 12:00 UTC unless you verify your e-mail.";
    private const string Due = "Account is due for removal. This can happen at any moment. Verify your e-mail now to keep it.";

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S1")]
    [InlineData(7 * 86400, 7)]
    [InlineData(7 * 86400 - 1, 7)]
    [InlineData(6 * 86400, 6)]
    [InlineData(6 * 86400 + 1, 7)]
    [InlineData(86400 + 1, 2)]
    [InlineData(2 * 86400, 2)]
    public void MoreThanADay_NIsRoundedUp(int seconds, int expected)
    {
        At(TimeSpan.FromSeconds(seconds)).ShouldBe(Days(expected));
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S2")]
    [InlineData(86400)]
    [InlineData(5 * 3600)]
    [InlineData(1)]
    public void UpToAndIncludingADay_IsTheLastDaySentence_WithTheFullDate(int seconds)
    {
        At(TimeSpan.FromSeconds(seconds)).ShouldBe(LastDay);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S3")]
    [InlineData(0)]
    [InlineData(-3 * 3600)]
    [InlineData(-30 * 86400)]
    public void ZeroOrLess_IsDue(int seconds)
    {
        At(TimeSpan.FromSeconds(seconds)).ShouldBe(Due);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public void NoMoment_SaysNothing()
    {
        RemovalNotice.For(null, _due).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void TheDate_IsUtcInvariantWithoutSeconds_AndAMidnightIsZeroZero()
    {
        RemovalNotice.Date(new DateTimeOffset(2026, 12, 25, 0, 0, 59, TimeSpan.Zero)).ShouldBe("25 December 2026, 00:00 UTC");
        RemovalNotice.Date(new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.FromHours(2))).ShouldBe("24 December 2026, 12:00 UTC");
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            RemovalNotice.Date(_due).ShouldBe("24 December 2026, 12:00 UTC");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // --- the claim -----------------------------------------------------------------------------------------------------------

    private static ClaimsPrincipal Principal(bool verified, DateTimeOffset? moment) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(_id, "anna.k@example.com", ["User"], verified, moment), "sid-test-0123456789ab");

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void Claim_IsWrittenForUnverifiedWithAMoment_AsTheMomentNeverTheNumber()
    {
        var user = Principal(false, _due);

        user.FindFirst("removal_due")!.Value.ShouldBe(_due.ToString("O", CultureInfo.InvariantCulture));
        SessionCookie.RemovalDueOf(user).ShouldBe(_due);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public void Claim_IsNotWrittenWhenVerified_AndNotWhenThereIsNoMoment()
    {
        Principal(true, _due).FindFirst("removal_due").ShouldBeNull();
        Principal(false, null).FindFirst("removal_due").ShouldBeNull();
        SessionCookie.RemovalDueOf(Principal(false, null)).ShouldBeNull();
        SessionCookie.RemovalDueOf(null).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S8")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("soon")]
    [InlineData("7")]
    [InlineData("2026-13-45")]
    public void AGarbageClaim_IsNoMoment_NoNumberAndNoException(string value)
    {
        var identity = new ClaimsIdentity([new Claim("email_verified", "false"), new Claim("removal_due", value)], "x");

        SessionCookie.RemovalDueOf(new ClaimsPrincipal(identity)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public void AnOldCookieWithTheClaim_ButAVerifiedAddress_HasNoMoment()
    {
        var identity = new ClaimsIdentity([new Claim("email_verified", "true"), new Claim("removal_due", _due.ToString("O", CultureInfo.InvariantCulture))], "x");

        SessionCookie.RemovalDueOf(new ClaimsPrincipal(identity)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S8")]
    public void AnOldCookieWithoutTheClaim_HasNoMoment()
    {
        var identity = new ClaimsIdentity([new Claim("email_verified", "false")], "x");

        SessionCookie.RemovalDueOf(new ClaimsPrincipal(identity)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public async Task Claim_SurvivesTheEncryptedCookie_AndGoesAwayWithANewTicketAfterVerifying()
    {
        using var host = SessionCookieHost.Create();
        var factory = host.Services.GetRequiredService<SessionTicketFactory>();
        var tokens = new AuthTokenPair("AT", "RT", 900, 14 * 24 * 3600);
        var context = host.NewContext();
        await SessionCookieHost.SignInAsync(context, factory.Create(tokens, new AuthMe(_id, "a@b.co", ["User"], false, _due), factory.AbsoluteEnd(tokens)));

        var back = await host.NewContext(cookies: SessionCookieHost.CookiePairs(context)).AuthenticateAsync(SessionCookie.Scheme);
        SessionCookie.RemovalDueOf(back.Principal).ShouldBe(_due);

        var verified = factory.Create(tokens, new AuthMe(_id, "a@b.co", ["User"], true, _due), factory.AbsoluteEnd(tokens));
        SessionCookie.RemovalDueOf(verified.Principal).ShouldBeNull();
    }

    // --- the wire ------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S8")]
    [InlineData("\"2026-12-24T12:00:00+00:00\"", true)]
    [InlineData("null", false)]
    [InlineData("7", false)]
    [InlineData("\"soon\"", false)]
    [InlineData("[\"2026-12-24T12:00:00Z\"]", false)]
    [InlineData("{\"a\":1}", false)]
    [InlineData("true", false)]
    public void Wire_OnlyAStringThatIsADateCounts_ElseNoMomentAndNoException(string json, bool expected)
    {
        var wire = JsonSerializer.Deserialize<JsonElement?>(json);

        AuthApiClient.ReadMoment(wire).HasValue.ShouldBe(expected);
        AuthApiClient.ReadMoment(null).ShouldBeNull();
        if (expected)
        {
            AuthApiClient.ReadMoment(wire).ShouldBe(_due);
        }
    }
}
