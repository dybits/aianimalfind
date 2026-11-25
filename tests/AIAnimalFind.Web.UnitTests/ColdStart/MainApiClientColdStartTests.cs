using System.Net;
using System.Text;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

/// <summary>The cold-start rules of the Main client (FEAT-019, ADR-0031): fake clock, stubbed handler, no network.</summary>
public sealed class MainApiClientColdStartTests : IDisposable
{
    private const string ListingJson = """
        {"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat","type":"Found","species":"Cat","status":"Active","areaText":"Vilnius",
         "approximateLocation":{"latitude":54.7233,"longitude":25.3327,"radiusMetres":500},"occurredOn":"2026-10-14","description":"x","hasChip":true,"sightingOnly":false,
         "photos":[],"contactShared":{"email":false,"phone":false},"createdAt":"2026-10-14T12:00:00+00:00","updatedAt":"2026-10-14T12:00:00+00:00","viewer":{"isAuthor":false,"isStaff":false}}
        """;

    private const string PageJson = """{"items":[],"page":1,"pageSize":4,"totalCount":0}""";

    private readonly ColdStartTestKit _kit = new();
    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    public void Dispose() => _kit.Dispose();

    private MainApiClient Create(StubHttpMessageHandler handler, bool signedIn = true)
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(120) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(signedIn ? "AT-token" : null);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger, _kit.Context);
    }

    private static string Problem(string code, int status = 503) =>
        $$"""{"type":"https://aianimalfind.dev/problems/{{code}}","title":"x","status":{{status}},"traceId":"00-abc"}""";

    /// <summary>A handler that waits until it is cancelled (a backend that does not answer) and counts the calls.</summary>
    private static StubHttpMessageHandler Hanging(TaskCompletionSource started, Action? onCall = null) =>
        new(async (_, ct) =>
        {
            onCall?.Invoke();
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

    private static StubHttpMessageHandler Sequence(params Func<HttpResponseMessage>[] replies)
    {
        var index = 0;
        return new StubHttpMessageHandler((_, _) =>
        {
            var reply = replies[Math.Min(Interlocked.Increment(ref index) - 1, replies.Length - 1)];
            return Task.FromResult(reply());
        });
    }

    private static HttpResponseMessage Gateway503(string code = "upstream-unavailable") =>
        StubHttpMessageHandler.Reply(HttpStatusCode.ServiceUnavailable, Problem(code), retryAfter: "30");

    private static NewListingRequest Request(Action? onOpen = null) =>
        new(new Dictionary<string, string> { ["type"] = "Found", ["species"] = "Cat" },
            [new PhotoFile(() => { onOpen?.Invoke(); return new MemoryStream(Encoding.ASCII.GetBytes("JPEGDATA")); }, 8)]);

    // ---- reads ----

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Read_PathUnknown_Transient_AfterNoticeAfter_StartsOneProbe_ReturnsWaking()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = Create(Hanging(started));

        var pending = client.SearchListingsAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken);
        await started.Task;
        pending.IsCompleted.ShouldBeFalse();
        _kit.Time.Advance(TimeSpan.FromSeconds(5));
        var result = await pending;
        await _kit.Waker.LastRun;

        result.IsSuccess.ShouldBeFalse();
        result.Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
        _kit.Probe.Verify(m => m.WakeAsync(It.IsAny<CancellationToken>()), Times.Once);
        _logger.Collector.GetSnapshot().ShouldContain(entry => entry.Id.Id == 7402 && entry.Message.Contains("elapsed", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Read_PathWaking_DoesNotCallMain()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler((_, _) => { calls++; return Task.FromResult(StubHttpMessageHandler.Reply(HttpStatusCode.OK, PageJson)); });
        _kit.Gate.TryBeginWake();

        var result = await Create(handler).SearchListingsAnonymousAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken);

        calls.ShouldBe(0);
        result.Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Read_PathFailed_ReturnsTimeoutWithoutCall()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler((_, _) => { calls++; return Task.FromResult(StubHttpMessageHandler.Reply(HttpStatusCode.OK, ListingJson)); });
        _kit.Gate.TryBeginWake();
        _kit.Gate.CompleteWake(success: false);

        var result = await Create(handler).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        calls.ShouldBe(0);
        result.Failure.Reason.ShouldBe(MainUnavailableReason.Timeout);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S5")]
    public async Task Read_PathReady_Uses10sBudget_AndAWarmFailureMarksSuspect()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _kit.Gate.MarkReady();
        var client = Create(Hanging(started));

        var pending = client.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        await started.Task;
        _kit.Time.Advance(TimeSpan.FromSeconds(5));
        pending.IsCompleted.ShouldBeFalse("a warm path keeps the normal 10 s budget");
        _kit.Time.Advance(TimeSpan.FromSeconds(5));
        var result = await pending;

        result.Failure.Reason.ShouldBe(MainUnavailableReason.Timeout);
        _kit.Gate.Current.ShouldBe(ColdStartState.Unknown);
        _kit.Probe.Verify(m => m.WakeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Read_Success_MarksReady()
    {
        var client = Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson));

        var result = await client.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        _kit.Gate.Current.ShouldBe(ColdStartState.Ready);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public async Task Read_4xxAndPlain500_AreNotWaited_GateUntouched(HttpStatusCode status)
    {
        var client = Create(StubHttpMessageHandler.Responding(status, Problem("not-found", (int)status)));

        var result = await client.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.Reason.ShouldNotBe(MainUnavailableReason.Waking);
        _kit.Gate.Current.ShouldBe(ColdStartState.Unknown);
        _kit.Probe.Verify(m => m.WakeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Read_GatewayUpstreamUnavailable_OnAColdPath_IsWaking()
    {
        var client = Create(Sequence(() => Gateway503()));

        var result = await client.SearchListingsAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken);
        await _kit.Waker.LastRun;

        result.Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
        _kit.Probe.Verify(m => m.WakeAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Wake_Probe_AnswersReady_OnSuccess_AndTransientOn502_FailedOn404()
    {
        var handler = Sequence(
            () => StubHttpMessageHandler.Reply(HttpStatusCode.OK, PageJson),
            () => StubHttpMessageHandler.Reply(HttpStatusCode.BadGateway),
            () => StubHttpMessageHandler.Reply(HttpStatusCode.NotFound, Problem("not-found", 404)));
        var client = Create(handler);

        (await client.WakeAsync(TestContext.Current.CancellationToken)).ShouldBe(WakeOutcome.Ready);
        (await client.WakeAsync(TestContext.Current.CancellationToken)).ShouldBe(WakeOutcome.Transient);
        (await client.WakeAsync(TestContext.Current.CancellationToken)).ShouldBe(WakeOutcome.Failed);

        handler.Requests.ShouldAllBe(request => request.Authorization == null, "the probe is anonymous");
        _kit.Gate.Current.ShouldBe(ColdStartState.Unknown, "the probe never consults or sets the gate");
    }

    // ---- writes ----

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Write_Create_503UpstreamUnavailable_RepeatsOnceThenSucceeds_RebuildingThePhotoStreams()
    {
        var opened = 0;
        var handler = Sequence(() => Gateway503(), () => StubHttpMessageHandler.Reply(HttpStatusCode.Created, ListingJson));
        var client = Create(handler);

        var result = await _kit.RunAsync(client.CreateListingAsync(Request(() => opened++), TestContext.Current.CancellationToken));

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
        opened.ShouldBe(2, "the multipart request is rebuilt for the repeat");
        _kit.Gate.Current.ShouldBe(ColdStartState.Ready);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Write_Create_RepeatedAfterAtMostFiveSeconds_EvenWhenRetryAfterSaysThirty()
    {
        var handler = Sequence(() => Gateway503("auth-keys-unavailable"), () => StubHttpMessageHandler.Reply(HttpStatusCode.Created, ListingJson));
        var client = Create(handler);

        var task = client.CreateListingAsync(Request(), TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        _kit.Time.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        task.IsCompleted.ShouldBeFalse();
        _kit.Time.Advance(TimeSpan.FromSeconds(1));

        (await task).IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Write_Create_StillNotForwardedAfterTheRepeat_IsAnOutage_NotRepeatedAgain()
    {
        var handler = Sequence(() => Gateway503());
        var client = Create(handler);

        var result = await _kit.RunAsync(client.CreateListingAsync(Request(), TestContext.Current.CancellationToken));

        handler.Requests.Count.ShouldBe(2);
        result.Failure.IsUnavailable.ShouldBeTrue();
        result.Failure.Reason.ShouldBe(MainUnavailableReason.ServerError);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Write_Create_BadGatewayTimeoutOr500_IsNotRepeated(HttpStatusCode status)
    {
        var handler = Sequence(() => StubHttpMessageHandler.Reply(status));
        var client = Create(handler);

        var result = await client.CreateListingAsync(Request(), TestContext.Current.CancellationToken);

        handler.Requests.Count.ShouldBe(1);
        result.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public async Task Write_Create_UsesTheRemaining120s_AndIsNotRepeatedAfterATimeout()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var client = Create(Hanging(started, () => calls++));

        var pending = client.CreateListingAsync(Request(), TestContext.Current.CancellationToken);
        await started.Task;
        _kit.Time.Advance(TimeSpan.FromSeconds(119));
        pending.IsCompleted.ShouldBeFalse();
        _kit.Time.Advance(TimeSpan.FromSeconds(1));
        var result = await pending;

        result.Failure.Reason.ShouldBe(MainUnavailableReason.Timeout);
        calls.ShouldBe(1, "a timeout may have reached Main: never repeated");
    }

    [Fact]
    [Trait("AC", "FEAT-019/BR-4")]
    public async Task Write_Create_ConnectionRefused_Repeats()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            return ++calls == 1
                ? throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")
                : Task.FromResult(StubHttpMessageHandler.Reply(HttpStatusCode.Created, ListingJson));
        });

        var result = await _kit.RunAsync(Create(handler).CreateListingAsync(Request(), TestContext.Current.CancellationToken));

        result.IsSuccess.ShouldBeTrue();
        calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-019/BR-4")]
    public async Task Write_Create_OtherConnectionErrors_AreNotRepeated()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            calls++;
            throw new HttpRequestException(HttpRequestError.SecureConnectionError, "tls");
        });

        var result = await Create(handler).CreateListingAsync(Request(), TestContext.Current.CancellationToken);

        calls.ShouldBe(1);
        result.Failure.Reason.ShouldBe(MainUnavailableReason.ConnectionFailed);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S7")]
    public async Task Write_Create_401WithoutToken_ReturnsAtOnce_NoCall()
    {
        var handler = Sequence(() => StubHttpMessageHandler.Reply(HttpStatusCode.Created, ListingJson));

        var result = await Create(handler, signedIn: false).CreateListingAsync(Request(), TestContext.Current.CancellationToken);

        result.Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task EditListing_KeepsTheUploadTimeout_NoColdHandling()
    {
        var handler = Sequence(() => Gateway503());
        var client = Create(handler);

        var result = await client.EditListingAsync(
            new EditListingRequest(Guid.NewGuid(), new Dictionary<string, string>(), [], []),
            TestContext.Current.CancellationToken);

        handler.Requests.Count.ShouldBe(1);
        result.IsSuccess.ShouldBeFalse();
        _kit.Gate.Current.ShouldBe(ColdStartState.Unknown);
    }
}
