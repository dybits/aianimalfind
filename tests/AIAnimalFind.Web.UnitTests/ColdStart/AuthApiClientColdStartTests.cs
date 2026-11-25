using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

/// <summary>The cold-start rules of the Auth client (FEAT-019, ADR-0031): fake clock, stubbed handler, no network.</summary>
public sealed class AuthApiClientColdStartTests : IDisposable
{
    private const string TokenJson = """
        {"access_token":"AT-secret-1","token_type":"Bearer","expires_in":900,"refresh_token":"RT-secret-1","refresh_token_expires_in":1209600}
        """;

    private const string MeJson = """
        {"id":"3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10","email":"anna.k@example.com","roles":["User"],"createdAt":"2026-10-01T10:00:00+00:00"}
        """;

    private readonly ColdStartTestKit _kit = new();
    private readonly FakeLogger<AuthApiClient> _logger = new();

    public void Dispose() => _kit.Dispose();

    private AuthApiClient Create(StubHttpMessageHandler handler, TimeSpan? timeout = null)
    {
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = timeout ?? TimeSpan.FromSeconds(65), LogoutTimeout = TimeSpan.FromSeconds(10) };
        var http = new HttpClient(handler);
        AuthApiClient.Configure(http, options);
        return new AuthApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _logger, _kit.Context);
    }

    private static string Problem(string code, int status) =>
        $$"""{"type":"https://aianimalfind.dev/problems/{{code}}","title":"x","status":{{status}},"traceId":"00-abc"}""";

    private static StubHttpMessageHandler Sequence(params Func<HttpResponseMessage>[] replies)
    {
        var index = 0;
        return new StubHttpMessageHandler((_, _) =>
        {
            var reply = replies[Math.Min(Interlocked.Increment(ref index) - 1, replies.Length - 1)];
            return Task.FromResult(reply());
        });
    }

    private static HttpResponseMessage Gateway503(string code = "auth-keys-unavailable") =>
        StubHttpMessageHandler.Reply(HttpStatusCode.ServiceUnavailable, Problem(code, 503), retryAfter: "30");

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public async Task Login_NotForwardedThenOk_Succeeds_WithOneRepeat()
    {
        var handler = Sequence(() => Gateway503(), () => StubHttpMessageHandler.Reply(HttpStatusCode.OK, TokenJson));

        var result = await _kit.RunAsync(Create(handler).LoginAsync("anna@example.com", "pw", TestContext.Current.CancellationToken));

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public async Task Google_UpstreamUnavailableThenOk_Succeeds()
    {
        var handler = Sequence(() => Gateway503("upstream-unavailable"), () => StubHttpMessageHandler.Reply(HttpStatusCode.OK, TokenJson));

        var result = await _kit.RunAsync(Create(handler).GoogleSignInAsync("id-token", "verifier", TestContext.Current.CancellationToken));

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Register_NotForwardedThenCreated_Succeeds_BodyIsSentAgain()
    {
        var handler = Sequence(() => Gateway503(), () => StubHttpMessageHandler.Reply(HttpStatusCode.Created, """{"verificationEmail":"Sent"}"""));

        var result = await _kit.RunAsync(Create(handler).RegisterAsync("anna@example.com", "pw", TestContext.Current.CancellationToken));

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
        handler.Requests[1].Body.ShouldBe(handler.Requests[0].Body);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task RegisterThenLogin_ShareOneDeadline()
    {
        // Register answers after 100 s of the fake clock: the login that follows has 20 s left, not a new 120 s.
        var calls = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            calls.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath.EndsWith("register", StringComparison.Ordinal))
            {
                _kit.Time.Advance(TimeSpan.FromSeconds(100));
                return StubHttpMessageHandler.Reply(HttpStatusCode.Created, """{"verificationEmail":"Sent"}""");
            }

            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });
        var client = Create(handler);

        (await client.RegisterAsync("anna@example.com", "pw", TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        var login = client.LoginAsync("anna@example.com", "pw", TestContext.Current.CancellationToken);
        await started.Task;
        _kit.Time.Advance(TimeSpan.FromSeconds(19));
        login.IsCompleted.ShouldBeFalse();
        _kit.Time.Advance(TimeSpan.FromSeconds(1));
        var result = await login;

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.Timeout);
        calls.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Login_TimeoutAt120s_IsNotRepeated()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            calls++;
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

        var pending = Create(handler).LoginAsync("anna@example.com", "pw", TestContext.Current.CancellationToken);
        await started.Task;
        _kit.Time.Advance(TimeSpan.FromSeconds(120));
        var result = await pending;

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.Timeout);
        calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S7")]
    public async Task Login_WrongPassword_401_ReturnsAtOnce_NoDelayNoRepeat()
    {
        var handler = Sequence(() => StubHttpMessageHandler.Reply(HttpStatusCode.Unauthorized, Problem("invalid-credentials", 401)));

        var result = await Create(handler).LoginAsync("anna@example.com", "wrong", TestContext.Current.CancellationToken);

        result.Failure.StatusCode.ShouldBe(401);
        result.Failure.IsUnavailable.ShouldBeFalse();
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Login_Plain500_IsReportedAtOnce_AndTheProblemCodeIsKept()
    {
        var handler = Sequence(() => StubHttpMessageHandler.Reply(HttpStatusCode.InternalServerError, Problem("internal-error", 500)));

        var result = await Create(handler).LoginAsync("anna@example.com", "pw", TestContext.Current.CancellationToken);

        result.Failure.IsUnavailable.ShouldBeTrue();
        result.Failure.Reason.ShouldBe(AuthUnavailableReason.ServerError);
        result.Failure.ProblemCode.ShouldBe("internal-error");
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Login_BadGateway_IsNotRepeated()
    {
        var handler = Sequence(() => StubHttpMessageHandler.Reply(HttpStatusCode.BadGateway));

        var result = await Create(handler).LoginAsync("anna@example.com", "pw", TestContext.Current.CancellationToken);

        result.Failure.IsUnavailable.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/Q2")]
    public async Task Me_KeepsThePerCallTimeout_AndIsNeverRepeated()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            calls++;
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

        var result = await Create(handler, timeout: TimeSpan.FromMilliseconds(50)).MeAsync("AT", TestContext.Current.CancellationToken);

        result.Failure.Reason.ShouldBe(AuthUnavailableReason.Timeout);
        calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/Q2")]
    public async Task Refresh_NotForwarded_IsNeverRepeated()
    {
        var handler = Sequence(() => Gateway503(), () => StubHttpMessageHandler.Reply(HttpStatusCode.OK, TokenJson));

        var result = await Create(handler).RefreshAsync("RT", TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-019/Q2")]
    public async Task Me_Ok_StillWorks()
    {
        var handler = Sequence(() => StubHttpMessageHandler.Reply(HttpStatusCode.OK, MeJson));

        var result = await Create(handler).MeAsync("AT", TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
    }
}
