using System.Net;
using System.Text.Json;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary><see cref="AuthApiClient.GoogleSignInAsync"/>: request shape and the answers of Auth's <c>POST /api/auth/google</c>.</summary>
public sealed class GoogleAuthApiClientTests
{
    private const string TokenJson = """
        {"access_token":"AT-secret-1","token_type":"Bearer","expires_in":900,"refresh_token":"RT-secret-1","refresh_token_expires_in":1209600}
        """;

    private const string IdToken = "eyJhbGciOiJSUzI1NiJ9.google-payload.google-signature";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";

    private readonly FakeLogger<AuthApiClient> _logger = new();

    private AuthApiClient Create(StubHttpMessageHandler handler)
    {
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/" };
        var http = new HttpClient(handler);
        AuthApiClient.Configure(http, options);
        return new AuthApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _logger);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    [Trait("AC", "FEAT-004/US-3/S11")]
    public async Task GoogleSignInAsync_Ok_PostsOnlyIdTokenAndVerifierWithoutBearerAndParsesThePair()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, TokenJson);

        var result = await Create(handler).GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.AccessToken.ShouldBe("AT-secret-1");
        result.Value.RefreshToken.ShouldBe("RT-secret-1");
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/google"));
        request.Authorization.ShouldBeNull();
        request.Headers.ShouldNotContainKey("Cookie");
        using var json = JsonDocument.Parse(request.Body!);
        json.RootElement.GetProperty("idToken").GetString().ShouldBe(IdToken);
        json.RootElement.GetProperty("nonceVerifier").GetString().ShouldBe(Verifier);
        json.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["idToken", "nonceVerifier"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S5")]
    public async Task GoogleSignInAsync_Unauthorized_WithTheExactNotVerifiedDetail_IsFlagged()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized,
            """{"title":"Unauthorized","status":401,"detail":"Your Google email address is not verified.","traceId":"00-abc-01"}""");

        var result = await Create(handler).GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.StatusCode.ShouldBe(401);
        result.Failure.GoogleEmailNotVerified.ShouldBeTrue();
        result.Failure.TraceId.ShouldBe("00-abc-01");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S6")]
    [InlineData("""{"status":401,"detail":"Google sign-in failed."}""")]
    [InlineData("""{"status":401,"detail":"your google email address is not verified."}""")]
    [InlineData("""{"status":401,"detail":"Your Google email address is not verified. "}""")]
    [InlineData("""{"status":401}""")]
    [InlineData("not json at all")]
    public async Task GoogleSignInAsync_Unauthorized_WithAnyOtherDetail_IsNotFlagged(string body)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized, body);

        var result = await Create(handler).GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);

        result.Failure.StatusCode.ShouldBe(401);
        result.Failure.GoogleEmailNotVerified.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S5")]
    public async Task LoginAsync_Unauthorized_WithTheNotVerifiedDetail_IsNeverFlagged()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized, """{"detail":"Your Google email address is not verified."}""");

        var result = await Create(handler).LoginAsync("anna.k@example.com", "Sunny-Meadow-42", CancellationToken.None);

        result.Failure.GoogleEmailNotVerified.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S8")]
    public async Task GoogleSignInAsync_ServiceUnavailable_KeepsTheStatusAndNoRetryIsMade()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, """{"status":503,"traceId":"t-1"}""", retryAfter: "30");

        var result = await Create(handler).GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);

        result.Failure.IsUnavailable.ShouldBeTrue();
        result.Failure.Reason.ShouldBe(AuthUnavailableReason.ServerError);
        result.Failure.StatusCode.ShouldBe(503);
        handler.Requests.Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S7")]
    [Trait("AC", "FEAT-004/US-3/S9")]
    [Trait("AC", "FEAT-004/US-3/S10")]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task GoogleSignInAsync_OtherStatuses_AreReturnedAsTheirStatus(HttpStatusCode status)
    {
        var handler = StubHttpMessageHandler.Responding(status, """{"status":1}""", retryAfter: status == HttpStatusCode.TooManyRequests ? "45" : null);

        var result = await Create(handler).GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);

        result.Failure.MappableStatus.ShouldBe((int)status);
        result.Failure.RetryAfter.ShouldBe(status == HttpStatusCode.TooManyRequests ? TimeSpan.FromSeconds(45) : null);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public async Task GoogleSignInAsync_Failures_NeverLogOrCarryTheIdTokenTheVerifierOrTheDetail()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, """{"detail":"boom","traceId":"t-9"}""");
        var client = Create(handler);

        var result = await client.GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);

        var logged = string.Join('\n', _logger.Collector.GetSnapshot().Select(r => r.Message));
        logged.ShouldNotContain(IdToken);
        logged.ShouldNotContain(Verifier);
        logged.ShouldNotContain("eyJ");
        logged.ShouldNotContain("boom");
        result.Failure.ToString().ShouldNotContain(IdToken);
        result.Failure.ToString().ShouldNotContain(Verifier);
        new GoogleSignInWire(IdToken, Verifier).ToString().ShouldBe("[redacted]");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public async Task GoogleSignInAsync_404_IsExpectedAndNotLogged_ButOtherOperationsStillLogIt()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.NotFound, """{"status":404}""");

        var google = await Create(handler).GoogleSignInAsync(IdToken, Verifier, CancellationToken.None);
        google.Failure.MappableStatus.ShouldBe(404);
        _logger.Collector.GetSnapshot().ShouldBeEmpty();

        await Create(StubHttpMessageHandler.Responding(HttpStatusCode.NotFound, """{"status":404}""")).MeAsync("AT", CancellationToken.None);
        _logger.Collector.GetSnapshot().ShouldHaveSingleItem().Id.Id.ShouldBe(7401);
    }
}
