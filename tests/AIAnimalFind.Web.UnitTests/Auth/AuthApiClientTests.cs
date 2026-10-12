using System.Net;
using System.Text.Json;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class AuthApiClientTests
{
    private const string TokenJson = """
        {"access_token":"AT-secret-1","token_type":"Bearer","expires_in":900,"refresh_token":"RT-secret-1","refresh_token_expires_in":1209600}
        """;

    private const string MeJson = """
        {"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10","email":"anna.k@example.com","roles":["User","Admin"],"createdAt":"2026-10-01T10:00:00+00:00"}
        """;

    private static readonly string[] _oneMessage = ["x"];

    private readonly FakeLogger<AuthApiClient> _logger = new();

    private static AuthApiOptions Options(TimeSpan? timeout = null, TimeSpan? logoutTimeout = null) => new()
    {
        BaseUrl = "https://auth.test/",
        Timeout = timeout ?? TimeSpan.FromSeconds(65),
        LogoutTimeout = logoutTimeout ?? TimeSpan.FromSeconds(10),
    };

    private AuthApiClient Create(StubHttpMessageHandler handler, AuthApiOptions? options = null)
    {
        options ??= Options();
        var http = new HttpClient(handler);
        AuthApiClient.Configure(http, options);
        return new AuthApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _logger);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void Configure_SetsBaseAddressNoClientTimeoutAndSixtyFourKilobyteCap()
    {
        using var http = new HttpClient();

        AuthApiClient.Configure(http, Options());

        http.BaseAddress.ShouldBe(new Uri("https://auth.test/"));
        http.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
        http.MaxResponseContentBufferSize.ShouldBe(64 * 1024);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task RegisterAsync_Created_SendsEmailAndPasswordAsJsonWithoutBearer()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, """{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"}""");

        var result = await Create(handler).RegisterAsync("anna.k@example.com", "Sunny-Meadow-42", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/register"));
        request.Authorization.ShouldBeNull();
        request.Headers.ShouldNotContainKey("Cookie");
        using var json = JsonDocument.Parse(request.Body!);
        json.RootElement.GetProperty("email").GetString().ShouldBe("anna.k@example.com");
        json.RootElement.GetProperty("password").GetString().ShouldBe("Sunny-Meadow-42");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task LoginAsync_Ok_ParsesTheSnakeCaseTokenPair()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, TokenJson);

        var result = await Create(handler).LoginAsync("anna.k@example.com", "Sunny-Meadow-42", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.AccessToken.ShouldBe("AT-secret-1");
        result.Value.RefreshToken.ShouldBe("RT-secret-1");
        result.Value.ExpiresInSeconds.ShouldBe(900);
        result.Value.RefreshTokenExpiresInSeconds.ShouldBe(1209600);
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Uri!.AbsolutePath.ShouldBe("/api/auth/login");
        request.Authorization.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task RefreshAsync_Ok_SendsOnlyTheRefreshTokenAndParsesThePair()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, TokenJson);

        var result = await Create(handler).RefreshAsync("RT-old", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Uri!.AbsolutePath.ShouldBe("/api/auth/refresh");
        request.Authorization.ShouldBeNull();
        using var json = JsonDocument.Parse(request.Body!);
        json.RootElement.GetProperty("refreshToken").GetString().ShouldBe("RT-old");
        json.RootElement.EnumerateObject().Count().ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S4")]
    public async Task MeAsync_Ok_SendsBearerAndNoBodyAndParsesEmailAndRoles()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, MeJson);

        var result = await Create(handler).MeAsync("AT-1", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Email.ShouldBe("anna.k@example.com");
        result.Value.Roles.ShouldBe(["User", "Admin"]);
        result.Value.Id.ShouldBe(Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"));
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Authorization.ShouldBe("Bearer AT-1");
        request.Body.ShouldBeNull();
        request.Uri!.AbsolutePath.ShouldBe("/api/auth/me");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S4")]
    public async Task MeAsync_BlankRoleNamesAndMissingRoles_AreDropped()
    {
        var withBlank = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10","email":"a@b.co","roles":["User"," ",null]}""");
        var without = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10","email":"a@b.co"}""");

        (await Create(withBlank).MeAsync("AT", CancellationToken.None)).Value.Roles.ShouldBe(["User"]);
        (await Create(without).MeAsync("AT", CancellationToken.None)).Value.Roles.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public async Task LogoutAsync_NoContent_SendsBearerAndRefreshToken()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);

        var result = await Create(handler).LogoutAsync("AT-1", "RT-1", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Authorization.ShouldBe("Bearer AT-1");
        request.Uri!.AbsolutePath.ShouldBe("/api/auth/logout");
        using var json = JsonDocument.Parse(request.Body!);
        json.RootElement.GetProperty("refreshToken").GetString().ShouldBe("RT-1");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S7")]
    public async Task LogoutAsync_UsesTheShorterLogoutTimeout()
    {
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        var options = Options(timeout: TimeSpan.FromMinutes(1), logoutTimeout: TimeSpan.FromMilliseconds(50));

        var result = await Create(handler, options).LogoutAsync("AT", "RT", CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.Reason.ShouldBe(AuthUnavailableReason.Timeout);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public async Task LoginAsync_BadRequestWithFieldErrors_ParsesErrorsAndTraceIdButNotTheText()
    {
        const string problem = """
            {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,
             "detail":"INTERNAL-DETAIL-TEXT","errors":{"email":["Email is required."],"password":["Password is required."]},"traceId":"00-abc123-def456-00"}
            """;
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, problem);

        var result = await Create(handler).LoginAsync("", "", CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        var failure = result.Failure;
        failure.StatusCode.ShouldBe(400);
        failure.IsUnavailable.ShouldBeFalse();
        failure.FieldErrors["email"].ShouldBe(["Email is required."]);
        failure.FieldErrors["password"].ShouldBe(["Password is required."]);
        failure.TraceId.ShouldBe("00-abc123-def456-00");
        failure.ToString().ShouldNotContain("INTERNAL-DETAIL-TEXT");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.UnsupportedMediaType)]
    public async Task LoginAsync_ClientErrorStatus_ReturnsFailureWithTheStatusOnly(HttpStatusCode status)
    {
        var handler = StubHttpMessageHandler.Responding(status, """{"title":"x","detail":"SECRET-AUTH-WORDING"}""");

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.StatusCode.ShouldBe((int)status);
        result.Failure.IsUnavailable.ShouldBeFalse();
        result.Failure.MappableStatus.ShouldBe((int)status);
        result.Failure.FieldErrors.ShouldBeEmpty();
        result.Failure.RetryAfter.ShouldBeNull();
        _logger.Collector.GetSnapshot().ShouldBeEmpty("expected failures are not log noise");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S5")]
    [InlineData("45", 45)]
    [InlineData("1800", 1800)]
    public async Task LoginAsync_TooManyRequests_ParsesRetryAfterSeconds(string header, int seconds)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, """{"title":"Too Many Requests"}""", header);

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.StatusCode.ShouldBe(429);
        result.Failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(null)]
    [InlineData("soon")]
    [InlineData("Wed, 21 Oct 2026 07:28:00 GMT")]
    public async Task LoginAsync_TooManyRequestsWithoutUsableRetryAfter_HasNoWait(string? header)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, null, header);

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.RetryAfter.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S7")]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task LoginAsync_ServerError_IsUnavailableAndSendsExactlyOneRequest(HttpStatusCode status)
    {
        var handler = StubHttpMessageHandler.Responding(status, """{"traceId":"trace-1","detail":"SQL exploded"}""");

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.IsUnavailable.ShouldBeTrue();
        result.Failure.Reason.ShouldBe(AuthUnavailableReason.ServerError);
        result.Failure.MappableStatus.ShouldBeNull();
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    public async Task RefreshAsync_ServerError_IsNotRetried()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable);

        var result = await Create(handler).RefreshAsync("RT", CancellationToken.None);

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.ServerError);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S7")]
    public async Task LoginAsync_ConnectionFailure_IsUnavailableAndSendsExactlyOneRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("connection refused to secret-host"));

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.ConnectionFailed);
        handler.Requests.Count.ShouldBe(1);
        _logger.Collector.GetSnapshot().ShouldHaveSingleItem().Message.ShouldNotContain("secret-host");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S7")]
    public async Task LoginAsync_Timeout_IsUnavailableAndSendsExactlyOneRequest()
    {
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var result = await Create(handler, Options(timeout: TimeSpan.FromMilliseconds(50))).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.Timeout);
        result.Failure.IsUnavailable.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S7")]
    public async Task LoginAsync_CallerCancellation_PropagatesAndIsNotATimeout()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await Should.ThrowAsync<OperationCanceledException>(async () =>
            await Create(handler).LoginAsync("a@b.co", "pw", cancellation.Token));

        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public async Task LoginAsync_ResponseOverSixtyFourKilobytes_IsUnavailable()
    {
        var huge = "{\"access_token\":\"" + new string('x', 70 * 1024) + "\"}";
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, huge);

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.IsUnavailable.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S7")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"access_token":"a","refresh_token":"","expires_in":900,"refresh_token_expires_in":10}""")]
    [InlineData("""{"access_token":"a","refresh_token":"r","expires_in":0,"refresh_token_expires_in":10}""")]
    [InlineData("""{"access_token":"a","refresh_token":"r","expires_in":900,"refresh_token_expires_in":0}""")]
    [InlineData("null")]
    public async Task LoginAsync_UnusableSuccessBody_IsInvalidResponse(string json)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, json);

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.InvalidResponse);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-5/S6")]
    [InlineData("""{"email":"a@b.co"}""")]
    [InlineData("""{"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000000","email":"a@b.co"}""")]
    public async Task MeAsync_IncompleteBody_IsInvalidResponse(string json)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, json);

        var result = await Create(handler).MeAsync("AT", CancellationToken.None);

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.InvalidResponse);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S3")]
    public async Task MeAsync_Unauthorized_ReturnsFailure401()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized);

        var result = await Create(handler).MeAsync("AT", CancellationToken.None);

        result.Failure.StatusCode.ShouldBe(401);
        result.Failure.IsUnavailable.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public async Task UnexpectedStatus_IsLoggedAsAuthCallFailedWithStatusOperationAndTraceIdOnly()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Forbidden, """{"traceId":"trace-77","detail":"SECRET-AUTH-WORDING eyJhbGciOi"}""");

        var result = await Create(handler).RefreshAsync("RT-secret", CancellationToken.None);

        result.Failure.StatusCode.ShouldBe(403);
        var record = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(7401);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain("refresh");
        record.Message.ShouldContain("403");
        record.Message.ShouldContain("trace-77");
        record.Message.ShouldNotContain("SECRET-AUTH-WORDING");
        record.Message.ShouldNotContain("eyJ");
        record.Message.ShouldNotContain("RT-secret");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S2")]
    [InlineData("has space")]
    [InlineData("evil\nline")]
    [InlineData("<script>")]
    public async Task ServerError_UnsafeTraceId_IsNotCarriedIntoTheLog(string traceId)
    {
        var body = JsonSerializer.Serialize(new { traceId });
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, body);

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.TraceId.ShouldBeNull();
        _logger.Collector.GetSnapshot().ShouldHaveSingleItem().Message.ShouldNotContain(traceId);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public async Task ServerError_TraceIdOverSixtyFourCharacters_IsDropped()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, "{\"traceId\":\"" + new string('a', 65) + "\"}");

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.TraceId.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public async Task BadRequest_MoreThanTenFieldErrors_AreBounded()
    {
        var errors = Enumerable.Range(0, 30).ToDictionary(i => $"f{i}", _ => _oneMessage);
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, JsonSerializer.Serialize(new { errors }));

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.FieldErrors.Count.ShouldBe(10);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public async Task BadRequest_NotJson_HasNoFieldErrors()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, "<html>nope</html>");

        var result = await Create(handler).LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.Failure.StatusCode.ShouldBe(400);
        result.Failure.FieldErrors.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public void SecretCarryingTypes_RedactTheirToString()
    {
        new AuthTokenPair("AT-secret", "RT-secret", 900, 100).ToString().ShouldNotContain("secret");
        new CredentialsWire("a@b.co", "pw-secret").ToString().ShouldNotContain("secret");
        new RefreshTokenWire("RT-secret").ToString().ShouldNotContain("secret");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void AuthResult_ValueOfFailureAndFailureOfSuccess_Throw()
    {
        var success = AuthResult<AuthUnit>.Success(new AuthUnit());
        var failed = AuthResult<AuthUnit>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout));

        Should.Throw<InvalidOperationException>(() => success.Failure);
        Should.Throw<InvalidOperationException>(() => failed.Value);
        Should.Throw<ArgumentNullException>(() => AuthResult<AuthUnit>.Failed(null!));
    }
}
