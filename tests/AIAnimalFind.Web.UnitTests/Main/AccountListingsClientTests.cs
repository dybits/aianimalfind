using System.Net;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-038 T1: the account page reads the person's listings (one page of 50) in the cold-start read mode, with the Bearer token.</summary>
public sealed class AccountListingsClientTests : IDisposable
{
    private const string PageJson = """{"items":[],"page":1,"pageSize":50,"total":0}""";

    private readonly ColdStartTestKit _kit = new();
    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    public void Dispose() => _kit.Dispose();

    private MainApiClient Create(StubHttpMessageHandler handler, string? token = "AT-token")
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(120) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger, _kit.Context);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task GetMyListingsForAccount_SendsTheBearerAndOnePageOfFifty()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        var result = await Create(handler).GetMyListingsForAccountAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri!.PathAndQuery.ShouldBe("/api/my/listings?page=1&pageSize=50");
        request.Authorization.ShouldBe("Bearer AT-token");
        MainApiClient.AccountListingsOperation.ShouldBe("account-listings");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task GetMyListingsForAccount_ColdMain_AfterNoticeAfter_EndsWaking()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

        var pending = Create(handler).GetMyListingsForAccountAsync(TestContext.Current.CancellationToken);
        await started.Task;
        pending.IsCompleted.ShouldBeFalse();
        _kit.Time.Advance(TimeSpan.FromSeconds(5));
        var result = await pending;

        result.IsSuccess.ShouldBeFalse();
        result.Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task GetMyListingsForAccount_401_IsAFailureResult()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized);

        var result = await Create(handler).GetMyListingsForAccountAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task GetMyListingsForAccount_NoToken_FailsWithoutACall()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        var result = await Create(handler, token: null).GetMyListingsForAccountAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.StatusCode.ShouldBe(401);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task AnonymousRead_StillSendsNoToken()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":4,"totalCount":0}""");

        await Create(handler).SearchListingsAnonymousAsync(new SearchListingsRequest(), TestContext.Current.CancellationToken);

        handler.Requests.ShouldHaveSingleItem().Authorization.ShouldBeNull();
    }
}
