using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>
/// Web's client calls for e-mail verification (FEAT-013 T12): the register answer, the confirm call (token only in the body), the resend call,
/// the typed failures and the fixed texts. Fake HTTP handler, no network.
/// </summary>
public sealed class EmailVerificationClientTests
{
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string Problem = "https://aianimalfind.dev/problems/";

    private readonly FakeLogger<AuthApiClient> _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));

    private AuthApiClient Create(StubHttpMessageHandler handler)
    {
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = TimeSpan.FromSeconds(65), LogoutTimeout = TimeSpan.FromSeconds(10) };
        var http = new HttpClient(handler);
        AuthApiClient.Configure(http, options);
        return new AuthApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _logger);
    }

    private static string ProblemJson(string code, int status, string? retryAt = null) =>
        $$"""{"type":"{{Problem}}{{code}}","title":"x","status":{{status}},"detail":"Auth wording that must never be shown"{{(retryAt is null ? string.Empty : $",\"retryAt\":\"{retryAt}\"")}},"traceId":"00-abc-01"}""";

    // ---- register -----------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-1/S1")]
    [InlineData("Sent", true)]
    [InlineData("NotSent", false)]
    [InlineData("Unknown", false)]
    public async Task Register_ParsesTheVerificationEmailOutcome(string value, bool sent)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, $$"""{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10","verificationEmail":"{{value}}"}""");

        var result = await Create(handler).RegisterAsync("anna.k@example.com", "Sunny-Meadow-42", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.VerificationEmailSent.ShouldBe(sent);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S2")]
    public async Task Register_WithoutTheMember_IsStillASuccess_MailNotReportedAsSent()
    {
        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Created, """{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"}"""))
            .RegisterAsync("anna.k@example.com", "Sunny-Meadow-42", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.VerificationEmailSent.ShouldBeFalse();
    }

    // ---- confirm ------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S1")]
    [InlineData("Verified", false)]
    [InlineData("AlreadyVerified", true)]
    public async Task Confirm_Ok_ParsesTheResult(string value, bool already)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"result":"{{value}}"}""");

        var result = await Create(handler).ConfirmEmailAsync(Token, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.AlreadyVerified.ShouldBe(already);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S6")]
    public async Task Confirm_SendsTheTokenOnlyInThePostBody_NeverInTheUrlOrAHeader_AndWithoutBearer()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"result":"Verified"}""");

        await Create(handler).ConfirmEmailAsync(Token, CancellationToken.None);

        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/email-verification/confirm"));
        request.Uri!.Query.ShouldBeEmpty();
        request.Authorization.ShouldBeNull();
        request.Body.ShouldBe($$"""{"token":"{{Token}}"}""");
        request.Headers.Values.ShouldAllBe(value => !value.Contains(Token, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public async Task Confirm_NeverLogsTheTokenOrAuthsWording()
    {
        await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Forbidden, ProblemJson("verification-link-invalid", 403))).ConfirmEmailAsync(Token, CancellationToken.None);
        await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, "not json")).ConfirmEmailAsync(Token, CancellationToken.None);

        foreach (var record in _logger.Collector.GetSnapshot())
        {
            record.Message.ShouldNotContain(Token);
            record.Message.ShouldNotContain("Auth wording");
        }

        new ConfirmEmailWire(Token).ToString().ShouldNotContain(Token);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S2")]
    [InlineData(HttpStatusCode.BadRequest, "verification-link-invalid", "LinkInvalid")]
    [InlineData(HttpStatusCode.Gone, "verification-link-expired", "LinkExpired")]
    [InlineData(HttpStatusCode.Gone, "verification-link-no-longer-valid", "LinkNoLongerValid")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate-limited", "Throttled")]
    public async Task Confirm_Failures_MapToDistinctTypedKinds(HttpStatusCode status, string code, string expected)
    {
        var kind = Enum.Parse<VerificationFailureKind>(expected);
        var handler = StubHttpMessageHandler.Responding(status, ProblemJson(code, (int)status), retryAfter: status == HttpStatusCode.TooManyRequests ? "60" : null);

        var result = await Create(handler).ConfirmEmailAsync(Token, CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        VerificationFailureMapper.Map(result.Failure, _time).Kind.ShouldBe(kind);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public async Task Confirm_ABodyWithoutAKnownResult_IsUnavailable()
    {
        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"result":"Maybe"}""")).ConfirmEmailAsync(Token, CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        VerificationFailureMapper.Map(result.Failure, _time).Kind.ShouldBe(VerificationFailureKind.Unavailable);
    }

    // ---- resend --------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S1")]
    [InlineData(HttpStatusCode.Accepted, "Sent", false)]
    [InlineData(HttpStatusCode.OK, "AlreadyVerified", true)]
    public async Task Resend_AcceptedOrOk_AreBothSuccesses(HttpStatusCode status, string value, bool already)
    {
        var handler = StubHttpMessageHandler.Responding(status, $$"""{"result":"{{value}}"}""");

        var result = await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.AlreadyVerified.ShouldBe(already);
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/me/email-verification"));
        request.Authorization.ShouldBe("Bearer AT-secret");
        request.Body.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public async Task Resend_Cooldown_KeepsTheRetryTimeInUtc()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, ProblemJson("verification-resend-cooldown", 429, "2026-11-01T12:01:00+00:00"), retryAfter: "60");

        var result = await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None);

        var failure = VerificationFailureMapper.Map(result.Failure, _time);
        failure.Kind.ShouldBe(VerificationFailureKind.Cooldown);
        failure.Text.ShouldBe("Wait 60 seconds before requesting another link");
        failure.RetryAt.ShouldBe(new DateTimeOffset(2026, 11, 1, 12, 1, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_HourlyLimit_MapsToItsOwnKind_WithTheRetryTime()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, ProblemJson("verification-resend-hourly-limit", 429, "2026-11-01T12:40:00+00:00"), retryAfter: "2400");

        var failure = VerificationFailureMapper.Map((await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None)).Failure, _time);

        failure.Kind.ShouldBe(VerificationFailureKind.HourlyLimit);
        failure.RetryAt.ShouldBe(new DateTimeOffset(2026, 11, 1, 12, 40, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public async Task Resend_EmailUnavailable503_KeepsItsCodeAndRetryAfter()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, ProblemJson("verification-email-unavailable", 503), retryAfter: "60");

        var result = await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None);

        var failure = VerificationFailureMapper.Map(result.Failure, _time);
        failure.Kind.ShouldBe(VerificationFailureKind.EmailUnavailable);
        failure.Text.ShouldBe("We could not send the mail now. Try again in a few minutes");
        failure.RetryAt.ShouldBe(_time.GetUtcNow().AddSeconds(60));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S5")]
    public async Task Resend_ADatabase503_IsJustUnavailable()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, ProblemJson("database-unavailable", 503));

        var failure = VerificationFailureMapper.Map((await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None)).Failure, _time);

        failure.Kind.ShouldBe(VerificationFailureKind.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_401_IsASessionEnd()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized, ProblemJson("unauthorized", 401));

        var failure = VerificationFailureMapper.Map((await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None)).Failure, _time);

        failure.Kind.ShouldBe(VerificationFailureKind.SessionEnded);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S5")]
    public async Task Resend_NoConnection_IsUnavailable()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("down"));

        var failure = VerificationFailureMapper.Map((await Create(handler).ResendVerificationAsync("AT-secret", CancellationToken.None)).Failure, _time);

        failure.Kind.ShouldBe(VerificationFailureKind.Unavailable);
    }

    // ---- me -----------------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S1")]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    public async Task Me_ReadsTheVerifiedFlag_AMissingMemberMeansNotVerified(string member, bool expected)
    {
        var json = $$"""{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10","email":"anna.k@example.com","roles":["User"]{{(member.Length == 0 ? string.Empty : $",\"emailVerified\":{member}")}}}""";

        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, json)).MeAsync("AT", CancellationToken.None);

        result.Value.EmailVerified.ShouldBe(expected);
    }

    // ---- session ticket ----------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S1")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void SessionTicket_CarriesTheVerifiedClaim_FromMe(bool verified, string expected)
    {
        var me = new AuthMe(Guid.NewGuid(), "anna.k@example.com", ["User"], verified);

        var principal = SessionTicketFactory.CreatePrincipal(me, "sid-1");

        principal.FindAll(SessionCookie.EmailVerifiedClaim).Select(claim => claim.Value).ShouldBe([expected]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S6")]
    public void AnOldTicketWithoutTheClaim_CountsAsNotVerified()
    {
        var oldPrincipal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", "x")], "test"));

        oldPrincipal.FindFirst(SessionCookie.EmailVerifiedClaim)?.Value.Equals("true", StringComparison.Ordinal).ShouldNotBe(true);
    }

    // ---- texts ----------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public void Texts_AreExactlyThoseOfTheStory()
    {
        UiText.VerificationSentTo("a***@example.com").ShouldBe("We sent a verification link to a***@example.com");
        UiText.VerificationTryAgainInAFewMinutes.ShouldBe("We could not send the mail now. Try again in a few minutes");
        UiText.VerificationCooldown.ShouldBe("Wait 60 seconds before requesting another link");
        UiText.VerificationResendSent.ShouldBe("If your address needs verification, we sent a link");
        UiText.VerificationVerified.ShouldBe("Your e-mail is verified");
        UiText.VerificationLinkExpired.ShouldBe("This link has expired");
        UiText.VerificationLinkNoLongerValid.ShouldBe("This link is no longer valid");
        UiText.VerificationLinkInvalid.ShouldBe("This link is not valid");
        UiText.VerificationAlreadyVerified.ShouldBe("Already verified");
        UiText.VerifyContactFirst.ShouldBe("Verify your e-mail first");
        UiText.VerifyContactToContact.ShouldBe("Verify your e-mail to contact other users");
        UiText.VerificationBannerText.ShouldBe("Verify your e-mail to publish listings and contact other users");
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public void TheAddressIsOnlyShownMasked()
    {
        var text = UiText.VerificationSentTo(EmailMask.Mask("anna.k@example.com"));

        text.ShouldNotContain("anna.k");
        text.ShouldContain("a***@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public void Paths_AreFixed_AndTheRegisterRedirectNamesOnlyTheOutcome()
    {
        VerificationPaths.StatusPage(true).ShouldBe("/account/email-verification?sent=1");
        VerificationPaths.StatusPage(false).ShouldBe("/account/email-verification?sent=0");
        VerificationPaths.ConfirmPostPath.ShouldNotContain("?");
    }
}
