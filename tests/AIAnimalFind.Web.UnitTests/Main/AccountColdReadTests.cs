using System.Net;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-038: the three reads of the account page and the header summary use the cold-start read mode, so a sleeping Main never costs the full time limit twice.</summary>
public sealed class AccountColdReadTests : IDisposable
{
    private readonly ColdStartTestKit _kit = new();
    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    public void Dispose() => _kit.Dispose();

    private MainApiClient Create(StubHttpMessageHandler handler)
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(120) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync("AT-token");
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger, _kit.Context);
    }

    private static StubHttpMessageHandler Hanging(TaskCompletionSource? started = null) =>
        new(async (_, ct) =>
        {
            started?.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        });

    private static IEnumerable<(string Name, Func<MainApiClient, Task<bool>> Call)> Calls() =>
    [
        ("requests", async c => (await c.GetReceivedRequestsForAccountAsync(Xunit.TestContext.Current.CancellationToken)).IsSuccess),
        ("preferences", async c => (await c.GetEmailPreferencesForAccountAsync(Xunit.TestContext.Current.CancellationToken)).IsSuccess),
        ("summary", async c => (await c.GetContactSummaryAsync(Xunit.TestContext.Current.CancellationToken)).IsSuccess),
    ];

    public static TheoryData<string> Names => ["requests", "preferences", "summary"];

    private static Func<MainApiClient, Task<bool>> Pick(string name) => Calls().Single(c => c.Name == name).Call;

    [Theory]
    [Trait("AC", "FEAT-038/US-1")]
    [MemberData(nameof(Names))]
    public async Task WhileTheGateSaysWaking_NoCallIsSent(string name)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");
        _kit.Gate.TryBeginWake();

        (await Pick(name)(Create(handler))).ShouldBeFalse();

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task ColdFirstView_GivesUpAfterNoticeAfter_ForAllThree_AndEndsWaking()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = Create(Hanging(started));
        var ct = Xunit.TestContext.Current.CancellationToken;

        var requests = client.GetReceivedRequestsForAccountAsync(ct);
        var preferences = client.GetEmailPreferencesForAccountAsync(ct);
        var summary = client.GetContactSummaryAsync(ct);
        await started.Task;
        requests.IsCompleted.ShouldBeFalse();
        _kit.Time.Advance(TimeSpan.FromSeconds(5));

        (await requests).Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
        (await preferences).Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
        (await summary).Failure.Reason.ShouldBe(MainUnavailableReason.Waking);
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-1")]
    [MemberData(nameof(Names))]
    public async Task WarmPath_KeepsTheNormalTimeout(string name)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _kit.Gate.MarkReady();
        var pending = Pick(name)(Create(Hanging(started)));

        await started.Task;
        _kit.Time.Advance(TimeSpan.FromSeconds(5));
        pending.IsCompleted.ShouldBeFalse("a warm path keeps the 10 s budget");
        _kit.Time.Advance(TimeSpan.FromSeconds(5));

        (await pending).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task SendsTheBearer_AndTheSameQueryAsBefore()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":20,"total":0}""");

        await Create(handler).GetReceivedRequestsForAccountAsync(Xunit.TestContext.Current.CancellationToken);

        var request = handler.Requests.ShouldHaveSingleItem();
        request.Uri!.PathAndQuery.ShouldBe("/api/my/contact-requests?box=received&page=1");
        request.Authorization.ShouldBe("Bearer AT-token");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task TheHeaderSummary_WhenMainSleeps_GivesNoNumber_AndIsNotStored()
    {
        var main = new Mock<IMainApiClient>();
        main.SetupSequence(m => m.GetContactSummaryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactSummaryWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Waking)))
            .ReturnsAsync(MainResult<ContactSummaryWire>.Success(new ContactSummaryWire { ReceivedOpen = 4 }));
        var badge = new ContactBadge(main.Object, new ContactBadgeCache(new FakeTimeProvider()));
        var person = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sid", "s1")], "test"));

        (await badge.GetReceivedOpenAsync(person, Xunit.TestContext.Current.CancellationToken)).ShouldBeNull();
        (await badge.GetReceivedOpenAsync(person, Xunit.TestContext.Current.CancellationToken)).ShouldBe(4);
    }
}
