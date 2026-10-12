using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary><c>POST /account/google</c> called as a method on a <see cref="DefaultHttpContext"/>: guards first, then the Auth answer per status.</summary>
public sealed class GoogleSignInEndpointTests
{
    private const string IdToken = "eyJhbGciOiJSUzI1NiJ9.google-payload.google-signature";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";

    private readonly Mock<IAntiforgery> _antiforgery = new();
    private readonly Mock<ISignInService> _signIn = new(MockBehavior.Strict);
    private readonly DefaultHttpContext _http = new();

    public GoogleSignInEndpointTests()
    {
        _http.Request.Method = "POST";
        _http.Request.Scheme = "https";
        _http.Request.Host = new HostString("localhost", 7201);
        _http.Request.ContentType = "application/json";
        _http.Request.Headers["X-CSRF-TOKEN"] = "request-token";
    }

    private static string Body(string? idToken = IdToken, string? verifier = Verifier, string? returnUrl = null) =>
        JsonSerializer.Serialize(new { idToken, nonceVerifier = verifier, returnUrl });

    private void SetBody(string json) => _http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));

    private void SetupSignIn(SignInOutcome outcome, string? returnUrl = null) =>
        _signIn.Setup(s => s.SignInWithGoogleAsync(_http, IdToken, Verifier, returnUrl, It.IsAny<CancellationToken>())).ReturnsAsync(outcome);

    private async Task<(int Status, JsonElement Json, string Raw)> RunAsync(IAntiforgery? antiforgery = null)
    {
        var result = await GoogleSignInEndpoint.HandleAsync(_http, antiforgery ?? _antiforgery.Object, _signIn.Object);
        _http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(_http);
        _http.Response.Body.Position = 0;
        var raw = await new StreamReader(_http.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(raw);
        return (_http.Response.StatusCode, document.RootElement.Clone(), raw);
    }

    private void VerifyNoAuthCall() => _signIn.Verify(
        s => s.SignInWithGoogleAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
        Times.Never);

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    [Trait("AC", "FEAT-004/US-3/S2")]
    public async Task HandleAsync_Success_AnswersWithTheLocalRedirectUrlOnly()
    {
        SetBody(Body(returnUrl: "/admin"));
        SetupSignIn(new SignInOutcome.Succeeded("/admin"), "/admin");

        var (status, json, raw) = await RunAsync();

        status.ShouldBe(200);
        json.GetProperty("redirectUrl").GetString().ShouldBe("/admin");
        json.EnumerateObject().Select(p => p.Name).ShouldBe(["redirectUrl"]);
        raw.ShouldNotContain(IdToken);
        raw.ShouldNotContain(Verifier);
        _http.Response.ContentType.ShouldStartWith("application/json");
        _antiforgery.Verify(a => a.ValidateRequestAsync(_http), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_ForwardsExactlyTheTokenAndTheVerifierOfTheRequest()
    {
        SetBody(Body());
        SetupSignIn(new SignInOutcome.Succeeded("/account"));

        await RunAsync();

        _signIn.Verify(s => s.SignInWithGoogleAsync(_http, IdToken, Verifier, null, It.IsAny<CancellationToken>()), Times.Once);
        _signIn.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S11")]
    public async Task HandleAsync_ExtraMembersInTheBody_AreIgnoredAndNeverReachAuth()
    {
        SetBody($$"""{"idToken":"{{IdToken}}","nonceVerifier":"{{Verifier}}","roles":["Admin"],"role":"Admin","email":"x@example.com"}""");
        SetupSignIn(new SignInOutcome.Succeeded("/account"));

        var (status, _, _) = await RunAsync();

        status.ShouldBe(200);
        _signIn.Verify(s => s.SignInWithGoogleAsync(_http, IdToken, Verifier, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S2")]
    [InlineData("https://evil.example/x")]
    [InlineData("/admin")]
    [InlineData(null)]
    public async Task HandleAsync_AlreadySignedIn_AnswersWithTheDefaultPathBeforeAntiforgeryAndDoesNotCallAuth(string? returnUrl)
    {
        var strict = new Mock<IAntiforgery>(MockBehavior.Strict);
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sid", "sid-1")], SessionCookie.Scheme));
        SetBody(Body(returnUrl: returnUrl));

        var (status, json, _) = await RunAsync(strict.Object);

        status.ShouldBe(200);
        json.GetProperty("redirectUrl").GetString().ShouldBe("/account");
        VerifyNoAuthCall();
        _http.Response.Headers.ContainsKey("Set-Cookie").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S2")]
    public async Task HandleAsync_AlreadySignedInWithAStaleAntiforgeryToken_StillAnswersWithTheLocalPath()
    {
        var strict = new Mock<IAntiforgery>(MockBehavior.Strict);
        strict.Setup(a => a.ValidateRequestAsync(It.IsAny<HttpContext>())).ThrowsAsync(new AntiforgeryValidationException("stale"));
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sid", "sid-1")], SessionCookie.Scheme));
        SetBody(Body());

        var (status, json, _) = await RunAsync(strict.Object);

        status.ShouldBe(200);
        json.GetProperty("redirectUrl").GetString().ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S3")]
    public async Task HandleAsync_SignedInButCrossSite_IsStillRefused()
    {
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sid", "sid-1")], SessionCookie.Scheme));
        _http.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        SetBody(Body());

        (await RunAsync()).Status.ShouldBe(400);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S3")]
    public async Task HandleAsync_InvalidAntiforgery_Returns400AndDoesNotCallAuth()
    {
        SetBody(Body());
        _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).ThrowsAsync(new AntiforgeryValidationException("bad token"));

        var (status, json, raw) = await RunAsync();

        status.ShouldBe(400);
        json.GetProperty("message").GetString().ShouldBe(UiText.ReloadAndTryAgain);
        raw.ShouldNotContain("bad token");
        VerifyNoAuthCall();
        _http.Response.Headers.ContainsKey("Set-Cookie").ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData(null)]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("application/jsonp")]
    [InlineData("multipart/form-data; boundary=x")]
    public async Task HandleAsync_NotJson_Returns400BeforeAnythingElse(string? contentType)
    {
        _http.Request.ContentType = contentType;
        SetBody(Body());

        var (status, _, _) = await RunAsync();

        status.ShouldBe(400);
        _antiforgery.VerifyNoOtherCalls();
        VerifyNoAuthCall();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("APPLICATION/JSON")]
    public async Task HandleAsync_JsonMediaTypeVariants_AreAccepted(string contentType)
    {
        _http.Request.ContentType = contentType;
        SetBody(Body());
        SetupSignIn(new SignInOutcome.Succeeded("/account"));

        (await RunAsync()).Status.ShouldBe(200);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("none")]
    public async Task HandleAsync_NonSameOriginFetchSite_Returns400AndDoesNotCallAuth(string site)
    {
        _http.Request.Headers["Sec-Fetch-Site"] = site;
        SetBody(Body());

        var (status, _, _) = await RunAsync();

        status.ShouldBe(400);
        _antiforgery.VerifyNoOtherCalls();
        VerifyNoAuthCall();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData("https://evil.example")]
    [InlineData("https://localhost:7202")]
    [InlineData("http://localhost:7201")]
    [InlineData("null")]
    [InlineData("https://localhost:7201.evil.example")]
    public async Task HandleAsync_ForeignOrigin_Returns400AndDoesNotCallAuth(string origin)
    {
        _http.Request.Headers["Origin"] = origin;
        SetBody(Body());

        var (status, _, _) = await RunAsync();

        status.ShouldBe(400);
        _antiforgery.VerifyNoOtherCalls();
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S3")]
    public async Task HandleAsync_SameOriginHeaders_AreAccepted()
    {
        _http.Request.Headers["Sec-Fetch-Site"] = "same-origin";
        _http.Request.Headers["Origin"] = "https://localhost:7201";
        SetBody(Body());
        SetupSignIn(new SignInOutcome.Succeeded("/account"));

        (await RunAsync()).Status.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_BodyOverEightKilobytes_Returns413WithoutReadingItAll()
    {
        SetBody(Body(idToken: new string('a', 9000)));

        var (status, _, _) = await RunAsync();

        status.ShouldBe(413);
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_DeclaredContentLengthOverEightKilobytes_Returns413()
    {
        SetBody(Body());
        _http.Request.ContentLength = 9000;

        (await RunAsync()).Status.ShouldBe(413);
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_BodyOfExactlyEightKilobytes_IsStillRead()
    {
        var padding = new string('x', GoogleSignInEndpoint.MaxBodyBytes - Encoding.UTF8.GetByteCount($$"""{"idToken":"{{IdToken}}","nonceVerifier":"{{Verifier}}","p":""}"""));
        SetBody($$"""{"idToken":"{{IdToken}}","nonceVerifier":"{{Verifier}}","p":"{{padding}}"}""");
        _http.Request.Body.Length.ShouldBe(GoogleSignInEndpoint.MaxBodyBytes);
        SetupSignIn(new SignInOutcome.Succeeded("/account"));

        (await RunAsync()).Status.ShouldBe(200);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"idToken":42,"nonceVerifier":"x"}""")]
    [InlineData("""{"idToken":"a"}""")]
    public async Task HandleAsync_UnreadableBody_Returns400(string body)
    {
        SetBody(body);

        var (status, json, _) = await RunAsync();

        status.ShouldBe(400);
        json.GetProperty("message").GetString().ShouldBe(UiText.BadRequest);
        VerifyNoAuthCall();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData(null, Verifier)]
    [InlineData("", Verifier)]
    [InlineData(IdToken, null)]
    [InlineData(IdToken, "")]
    [InlineData(IdToken, "too-short")]
    [InlineData(IdToken, "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXkX")]
    [InlineData(IdToken, "dBjftJeZ4CVP+mB92K27uhbUJU1p1r/wW1gFWFOEjXk")]
    [InlineData(IdToken, "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjX=")]
    [InlineData(IdToken, "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjX\n")]
    public async Task HandleAsync_MissingOrMalformedMembers_Returns400(string? idToken, string? verifier)
    {
        SetBody(Body(idToken, verifier));

        var (status, _, _) = await RunAsync();

        status.ShouldBe(400);
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_TokenAtAndOverTheLimit_IsAcceptedAndRejected()
    {
        var atLimit = new string('a', GoogleSignInRequest.MaxIdTokenLength);
        SetBody(Body(idToken: atLimit));
        _signIn.Setup(s => s.SignInWithGoogleAsync(_http, atLimit, Verifier, null, It.IsAny<CancellationToken>())).ReturnsAsync(new SignInOutcome.Succeeded("/account"));
        (await RunAsync()).Status.ShouldBe(200);

        SetBody(Body(idToken: atLimit + "a"));
        (await RunAsync()).Status.ShouldBe(400);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_ReturnUrlOver2048Characters_Returns400()
    {
        SetBody(Body(returnUrl: "/" + new string('a', ReturnUrlPolicy.MaxLength)));

        (await RunAsync()).Status.ShouldBe(400);
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public async Task HandleAsync_EvilReturnUrl_IsPassedOnAndTheOutcomeDecidesTheLocalPath()
    {
        SetBody(Body(returnUrl: "//evil.example"));
        SetupSignIn(new SignInOutcome.Succeeded("/account"), "//evil.example");

        var (_, json, _) = await RunAsync();

        json.GetProperty("redirectUrl").GetString().ShouldBe("/account");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S5")]
    [Trait("AC", "FEAT-004/US-3/S6")]
    [Trait("AC", "FEAT-004/US-3/S7")]
    [Trait("AC", "FEAT-004/US-3/S8")]
    [Trait("AC", "FEAT-004/US-3/S9")]
    [InlineData(401, true, "GoogleUnverified")]
    [InlineData(401, false, "GoogleRejected")]
    [InlineData(404, false, "GoogleDisabled")]
    [InlineData(409, false, "Conflict")]
    [InlineData(503, false, "GoogleUnavailable")]
    [InlineData(502, false, "Unavailable")]
    [InlineData(400, false, "Validation")]
    public async Task HandleAsync_EachAuthFailure_GivesItsStatusAndExactFixedMessage(int expectedStatus, bool unverified, string kindName)
    {
        SetBody(Body());
        var failure = AuthProblemMapper.Map(
            AuthFlow.Google,
            kindName switch
            {
                "Validation" => 400,
                "GoogleUnverified" or "GoogleRejected" => 401,
                "GoogleDisabled" => 404,
                "Conflict" => 409,
                "GoogleUnavailable" => 503,
                _ => 500,
            },
            googleEmailNotVerified: unverified);
        failure.Kind.ToString().ShouldBe(kindName);
        SetupSignIn(new SignInOutcome.Failed(failure));

        var (status, json, raw) = await RunAsync();

        status.ShouldBe(expectedStatus);
        json.GetProperty("message").GetString().ShouldBe(failure.Summary);
        json.TryGetProperty("redirectUrl", out _).ShouldBeFalse();
        json.TryGetProperty("retryAfterSeconds", out _).ShouldBeFalse();
        raw.ShouldNotContain("type");
        raw.ShouldNotContain("traceId");
        raw.ShouldNotContain(IdToken);
        raw.ShouldNotContain(Verifier);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S10")]
    public async Task HandleAsync_Throttled_GivesTheWaitMessageAndTheSecondsRoundedUp()
    {
        SetBody(Body());
        SetupSignIn(new SignInOutcome.Failed(AuthProblemMapper.Map(AuthFlow.Google, 429, retryAfter: TimeSpan.FromSeconds(45.2))));

        var (status, json, _) = await RunAsync();

        status.ShouldBe(429);
        json.GetProperty("message").GetString().ShouldBe("Too many attempts. Try again in 46 seconds.");
        json.GetProperty("retryAfterSeconds").GetInt32().ShouldBe(46);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S10")]
    public async Task HandleAsync_ThrottledWithoutWait_GivesTheMessageOnly()
    {
        SetBody(Body());
        SetupSignIn(new SignInOutcome.Failed(AuthProblemMapper.Map(AuthFlow.Google, 429)));

        var (status, json, _) = await RunAsync();

        status.ShouldBe(429);
        json.GetProperty("message").GetString().ShouldBe(UiText.ThrottledWithoutWait);
        json.TryGetProperty("retryAfterSeconds", out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_UnexpectedOutcome_GivesTheGenericUnavailableAnswer()
    {
        SetBody(Body());
        SetupSignIn(new SignInOutcome.AccountCreatedPleaseSignIn("anna.k@example.com"));

        var (status, json, raw) = await RunAsync();

        status.ShouldBe(502);
        json.GetProperty("message").GetString().ShouldBe(UiText.Unavailable);
        raw.ShouldNotContain("anna.k");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S3")]
    public async Task MapGoogleSignIn_IsAnonymousPostOnlyAndHiddenFromOpenApi()
    {
        await using var app = WebApplication.CreateBuilder().Build();

        app.MapGoogleSignIn();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ShouldHaveSingleItem();
        endpoint.RoutePattern.RawText.ShouldBe("/account/google");
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<IAuthorizeData>().ShouldBeNull();
        endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
        Should.Throw<ArgumentNullException>(() => GoogleSignInEndpoint.MapGoogleSignIn(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public void Request_ToString_IsRedacted()
    {
        new GoogleSignInRequest(IdToken, Verifier, "/account").ToString().ShouldBe("[redacted]");
    }
}
