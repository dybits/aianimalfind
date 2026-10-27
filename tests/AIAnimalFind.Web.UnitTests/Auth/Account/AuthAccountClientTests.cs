using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Account;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth.Account;

/// <summary>The account deletion client: Bearer token, only the needed member is sent, failures become codes (no body text), no retry.</summary>
public sealed class AuthAccountClientTests
{
    private const string InfoJson = """{"reauthentication":"Password","blockedReason":null}""";
    private const string DeletedJson = """{"deletedAt":"2026-10-27T10:15:00+00:00","dataErasure":"Completed"}""";

    private readonly Mock<ISessionAccessToken> _tokens = new();
    private readonly FakeLogger<AuthAccountClient> _logger = new();

    private AuthAccountClient Create(StubHttpMessageHandler handler, string? token = "AT-secret-token", TimeSpan? timeout = null)
    {
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = timeout ?? TimeSpan.FromSeconds(10) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        AuthAccountClient.Configure(http, options);
        return new AuthAccountClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);
    }

    private static string Problem(string? type, int status, string? traceId = "00-abc123", string detail = "secret detail text") =>
        $$"""{"type":{{(type is null ? "null" : "\"" + type + "\"")}},"title":"t","status":{{status}},"detail":"{{detail}}","traceId":{{(traceId is null ? "null" : "\"" + traceId + "\"")}}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task GetInfo_SendsAGetWithTheBearerToken_AndParsesTheAnswer()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"reauthentication":"ConfirmationWord","blockedReason":"LastAdmin"}""");

        var result = await Create(handler).GetDeletionInfoAsync(Ct);

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/me/deletion"));
        request.Authorization.ShouldBe("Bearer AT-secret-token");
        request.Body.ShouldBeNull();
        result.Value.UsesConfirmationWord.ShouldBeTrue();
        result.Value.IsLastAdminBlocked.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task GetInfo_PasswordAccount_IsNotBlocked()
    {
        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, InfoJson)).GetDeletionInfoAsync(Ct);

        result.Value.UsesConfirmationWord.ShouldBeFalse();
        result.Value.IsLastAdminBlocked.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task Delete_WithAPassword_PostsOnlyThePassword()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, DeletedJson);

        var result = await Create(handler).DeleteAccountAsync("my-pass-1", null, Ct);

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/me/deletion"));
        request.Body.ShouldBe("""{"password":"my-pass-1"}""");
        request.Authorization.ShouldBe("Bearer AT-secret-token");
        result.Value.DeletedAt.ShouldBe(new DateTimeOffset(2026, 10, 27, 10, 15, 0, TimeSpan.Zero));
        result.Value.DataErasure.ShouldBe("Completed");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S2")]
    public async Task Delete_WithTheConfirmationWord_PostsOnlyTheWord()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, DeletedJson);

        await Create(handler).DeleteAccountAsync(null, "DELETE", Ct);

        handler.Requests.Single().Body.ShouldBe("""{"confirmationWord":"DELETE"}""");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task NoToken_Gives401_WithoutAnyHttpCall()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, DeletedJson);
        var client = Create(handler, token: null);

        (await client.GetDeletionInfoAsync(Ct)).Failure.StatusCode.ShouldBe(401);
        (await client.DeleteAccountAsync("pw", null, Ct)).Failure.StatusCode.ShouldBe(401);

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("reauthentication-failed", 400)]
    [InlineData("last-admin", 409)]
    [InlineData("role-change-in-progress", 409)]
    [InlineData("account-deleted", 410)]
    [InlineData("reauthentication-locked", 429)]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Failure_CarriesTheStableCodeAndNoBodyText(string code, int status)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem(ProblemCodes.Prefix + code, status), retryAfter: "900");

        var failure = (await Create(handler).DeleteAccountAsync("pw", null, Ct)).Failure;

        failure.StatusCode.ShouldBe(status);
        failure.Code.ShouldBe(code);
        failure.TraceId.ShouldBe("00-abc123");
        failure.IsUnavailable.ShouldBeFalse();
        failure.ToString().ShouldNotContain("secret detail text");
        failure.IsAlreadyDeleted.ShouldBe(status == 410);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Failure_429_ParsesRetryAfter_AndAnUnusableValueGivesNone()
    {
        var withHeader = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem(ProblemCodes.Prefix + "reauthentication-locked", 429), retryAfter: "901");
        var without = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem(null, 429), retryAfter: "soon");

        (await Create(withHeader).DeleteAccountAsync("pw", null, Ct)).Failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(901));
        (await Create(without).DeleteAccountAsync("pw", null, Ct)).Failure.RetryAfter.ShouldBeNull();
    }

    [Theory]
    [InlineData("https://evil.example/problems/last-admin")]
    [InlineData("https://aianimalfind.dev/problems/Last_Admin")]
    [InlineData(null)]
    public async Task Failure_ForeignProblemType_HasNoCode(string? type)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem(type, 409));

        (await Create(handler).DeleteAccountAsync("pw", null, Ct)).Failure.Code.ShouldBeNull();
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Failure_5xx_IsUnavailable_AndLoggedWithoutThePasswordOrTheBody(int status)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem("https://aianimalfind.dev/problems/database-unavailable", status));

        var failure = (await Create(handler).DeleteAccountAsync("my-pass-1", null, Ct)).Failure;

        failure.IsUnavailable.ShouldBeTrue();
        failure.Reason.ShouldBe(AccountUnavailableReason.ServerError);
        failure.Code.ShouldBeNull();
        var log = _logger.Collector.GetSnapshot().Single();
        log.Message.ShouldContain("delete-account");
        log.Message.ShouldNotContain("my-pass-1");
        log.Message.ShouldNotContain("AT-secret-token");
        log.Message.ShouldNotContain("secret detail text");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Failure_Timeout_IsUnavailable_AndTheCallIsNotRepeated()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            return StubHttpMessageHandler.Reply(HttpStatusCode.OK, DeletedJson);
        });

        var failure = (await Create(handler, timeout: TimeSpan.FromMilliseconds(50)).DeleteAccountAsync("pw", null, Ct)).Failure;

        failure.Reason.ShouldBe(AccountUnavailableReason.Timeout);
        calls.ShouldBe(1);
    }

    [Fact]
    public async Task Failure_ConnectionError_IsUnavailable_AndNothingIsRetried()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            Interlocked.Increment(ref calls);
            throw new HttpRequestException("connection refused auth.internal");
        });

        var failure = (await Create(handler).GetDeletionInfoAsync(Ct)).Failure;

        failure.Reason.ShouldBe(AccountUnavailableReason.ConnectionFailed);
        calls.ShouldBe(1);
        _logger.Collector.GetSnapshot().Single().Message.ShouldNotContain("auth.internal");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    public async Task Ok_WithAnUnreadableBody_IsUnavailable(string body)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, body);

        var failure = (await Create(handler).GetDeletionInfoAsync(Ct)).Failure;

        failure.Reason.ShouldBe(AccountUnavailableReason.InvalidResponse);
    }

    [Fact]
    public async Task CallerCancels_TheCancellationIsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await cts.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            return StubHttpMessageHandler.Reply(HttpStatusCode.OK, DeletedJson);
        });

        await Should.ThrowAsync<OperationCanceledException>(() => Create(handler).GetDeletionInfoAsync(cts.Token));
    }

    [Fact]
    public async Task Failure_UnexpectedStatus_IsLoggedOnceWithoutPersonalData()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Forbidden, Problem(null, 403));

        var failure = (await Create(handler).GetDeletionInfoAsync(Ct)).Failure;

        failure.StatusCode.ShouldBe(403);
        _logger.Collector.GetSnapshot().Single().Message.ShouldContain("unexpected-status");
    }

    [Fact]
    public void Configure_SetsTheBaseAddressNoOverallTimeoutAndA64KbCap()
    {
        using var http = new HttpClient();

        AuthAccountClient.Configure(http, new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = TimeSpan.FromSeconds(65) });

        http.BaseAddress.ShouldBe(new Uri("https://auth.test/"));
        http.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
        http.MaxResponseContentBufferSize.ShouldBe(64 * 1024);
    }
}
