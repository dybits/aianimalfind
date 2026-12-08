using AIAnimalFind.Web.Auth;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA concurrency checks for BR-4: many sessions and many tabs at once, mixed outcomes, no reuse of a consumed refresh token.</summary>
public sealed class SessionRefreshConcurrencyTests
{
    public SessionRefreshConcurrencyTests() => _state = new SessionRefreshState(_time);

    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));

    private readonly SessionRefreshState _state;

    // Created once, before any parallel call: a lazy ??= here would race and give two tabs two different states.
    private SessionRefreshState State => _state;

    /// <summary>A new coordinator per call, all over one shared state: like one scoped coordinator per request.</summary>
    private SessionRefreshCoordinator Create() => new(_client.Object, State, Options.Create(new SessionOptions()));

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_FiftySessionsWithEightTabsEach_CallAuthExactlyOncePerSessionAndNeverReuseAToken()
    {
        var refreshCalls = new System.Collections.Concurrent.ConcurrentBag<string>();
        _client.Setup(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async (string refreshToken, CancellationToken _) =>
            {
                refreshCalls.Add(refreshToken);
                await Task.Delay(5, TestContext.Current.CancellationToken);
                return AuthResult<AuthTokenPair>.Success(new AuthTokenPair($"AT-{refreshToken}", $"new-{refreshToken}", 900, 1000));
            });
        _client.Setup(c => c.MeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(_userId, "anna.k@example.com", ["User"])));
        var calls = Enumerable.Range(0, 50)
            .SelectMany(session => Enumerable.Range(0, 8).Select(_ => (Session: session, Task: Task.Run(
                () => Create().RefreshAsync($"sid-{session}", $"RT-{session}", CancellationToken.None),
                TestContext.Current.CancellationToken))))
            .ToList();
        await Task.WhenAll(calls.Select(c => c.Task)).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        refreshCalls.Count.ShouldBe(50);
        refreshCalls.Distinct().Count().ShouldBe(50, "a refresh token must never be sent twice");
        foreach (var group in calls.GroupBy(c => c.Session))
        {
            group.Select(c => c.Task.Result).ShouldAllBe(r => r is SessionRefreshResult.Refreshed);
            group.Select(c => ((SessionRefreshResult.Refreshed)c.Task.Result).Tokens.RefreshToken).Distinct().ShouldBe([$"new-RT-{group.Key}"]);
        }

        State.ActiveGateCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    public async Task RefreshAsync_AuthDownForEightParallelTabs_IsAskedOnceAndEveryTabStaysSignedInWithTheOldTokens()
    {
        var calls = 0;
        _client.Setup(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                Interlocked.Increment(ref calls);
                await Task.Delay(10, TestContext.Current.CancellationToken);
                return AuthResult<AuthTokenPair>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout));
            });
        var coordinator = Create();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => Create().RefreshAsync("sid-1", "RT-old", CancellationToken.None), TestContext.Current.CancellationToken)))
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        calls.ShouldBe(1);
        results.ShouldAllBe(r => r is SessionRefreshResult.Deferred);
        State.ActiveGateCount.ShouldBe(0);

        // A later page load after the back-off asks again, and only then.
        _time.Advance(TimeSpan.FromSeconds(31));
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_TheSharedRefreshOutlivesAnAbortedFirstCaller_AndTheOtherTabStillGetsTheNewPair()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AuthResult<AuthTokenPair>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        _client.Setup(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()))
            .Returns((string _, CancellationToken token) =>
            {
                seen = token;
                entered.TrySetResult();
                return release.Task;
            });
        _client.Setup(c => c.MeAsync("AT-new", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(_userId, "anna.k@example.com", ["User"])));
        var coordinator = Create();
        using var firstTab = new CancellationTokenSource();

        var first = coordinator.RefreshAsync("sid-1", "RT-old", firstTab.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var second = Create().RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        await firstTab.CancelAsync();
        release.SetResult(AuthResult<AuthTokenPair>.Success(new AuthTokenPair("AT-new", "RT-new", 900, 1000)));

        (await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).ShouldBeOfType<SessionRefreshResult.Refreshed>();
        await first.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        seen.CanBeCanceled.ShouldBeFalse("the call to Auth must not be tied to one browser request");
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
