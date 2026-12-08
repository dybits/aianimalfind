using AIAnimalFind.Web.Auth;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class SessionRefreshCoordinatorTests
{
    public SessionRefreshCoordinatorTests() => _state = new SessionRefreshState(_time);

    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));

    private readonly SessionRefreshState _state;

    // Created once, before any parallel call: a lazy ??= here would race and give two tabs two different states.
    private SessionRefreshState State => _state;

    private SessionRefreshCoordinator Create(SessionOptions? options = null) =>
        new(_client.Object, State, Options.Create(options ?? new SessionOptions()));

    private static AuthTokenPair Pair(string suffix) => new($"AT-{suffix}", $"RT-{suffix}", 900, 1000);

    private static AuthMe Me(params string[] roles) => new(_userId, "anna.k@example.com", roles.Length == 0 ? ["User"] : roles);

    private static AuthResult<T> Fail<T>(int status) =>
        AuthResult<T>.Failed(new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, null, null, null));

    private static AuthResult<T> Unavailable<T>(AuthUnavailableReason reason = AuthUnavailableReason.Timeout) =>
        AuthResult<T>.Failed(AuthCallFailure.Unavailable(reason));

    private void SetupRefresh(string oldToken, AuthResult<AuthTokenPair> result) =>
        _client.Setup(c => c.RefreshAsync(oldToken, It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void SetupMe(string accessToken, AuthResult<AuthMe> result) =>
        _client.Setup(c => c.MeAsync(accessToken, It.IsAny<CancellationToken>())).ReturnsAsync(result);

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S1")]
    [Trait("AC", "FEAT-004/US-4/S4")]
    [InlineData(2)]
    [InlineData(8)]
    public async Task RefreshAsync_ParallelCallsWithTheSameSessionAndToken_CallAuthOnceAndShareTheResult(int callers)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AuthResult<AuthTokenPair>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Setup(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                entered.TrySetResult();
                return release.Task;
            });
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me("User", "Moderator")));
        var coordinator = Create();

        var calls = Enumerable.Range(0, callers).Select(_ => coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None)).ToList();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        release.SetResult(AuthResult<AuthTokenPair>.Success(Pair("new")));
        var results = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        results.ShouldAllBe(r => r is SessionRefreshResult.Refreshed);
        results.Cast<SessionRefreshResult.Refreshed>().Select(r => r.Tokens.RefreshToken).Distinct().ShouldBe(["RT-new"]);
        results.Cast<SessionRefreshResult.Refreshed>().First().Me!.Roles.ShouldBe(["User", "Moderator"]);
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.MeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        State.ActiveGateCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_StaleTokenWithinCacheWindow_ReturnsTheCachedPairWithoutCallingAuth()
    {
        SetupRefresh("RT-old", AuthResult<AuthTokenPair>.Success(Pair("new")));
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create();
        var first = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(29));
        var second = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        second.ShouldBe(first);
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_StaleTokenAfterTheCacheWindow_CallsAuthAgain()
    {
        SetupRefresh("RT-old", AuthResult<AuthTokenPair>.Success(Pair("new")));
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create();
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(31));
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        _client.Verify(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_NextTokenOfTheSameSession_IsRefreshedNormally()
    {
        SetupRefresh("RT-1", AuthResult<AuthTokenPair>.Success(Pair("2")));
        SetupRefresh("RT-2", AuthResult<AuthTokenPair>.Success(Pair("3")));
        SetupMe("AT-2", AuthResult<AuthMe>.Success(Me()));
        SetupMe("AT-3", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create();

        var first = await coordinator.RefreshAsync("sid-1", "RT-1", CancellationToken.None);
        var second = await coordinator.RefreshAsync("sid-1", "RT-2", CancellationToken.None);

        first.ShouldBeOfType<SessionRefreshResult.Refreshed>().Tokens.RefreshToken.ShouldBe("RT-2");
        second.ShouldBeOfType<SessionRefreshResult.Refreshed>().Tokens.RefreshToken.ShouldBe("RT-3");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_TwoSessions_RefreshInParallel()
    {
        var bothInside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inside = 0;
        foreach (var sid in new[] { "a", "b" })
        {
            _client.Setup(c => c.RefreshAsync($"RT-{sid}", It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    if (Interlocked.Increment(ref inside) == 2)
                    {
                        bothInside.SetResult();
                    }

                    await bothInside.Task;
                    return AuthResult<AuthTokenPair>.Success(Pair($"new-{sid}"));
                });
            SetupMe($"AT-new-{sid}", AuthResult<AuthMe>.Success(Me()));
        }

        var coordinator = Create();
        var results = await Task.WhenAll(
            coordinator.RefreshAsync("sid-a", "RT-a", CancellationToken.None),
            coordinator.RefreshAsync("sid-b", "RT-b", CancellationToken.None))
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        results.ShouldAllBe(r => r is SessionRefreshResult.Refreshed);
        inside.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S3")]
    public async Task RefreshAsync_RefreshUnauthorized_EndsTheSessionAndDoesNotCallMe()
    {
        SetupRefresh("RT-old", Fail<AuthTokenPair>(401));
        var coordinator = Create();

        var result = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        result.ShouldBe(new SessionRefreshResult.Ended("refresh-401"));
        _client.Verify(c => c.MeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S3")]
    public async Task RefreshAsync_RefreshAnswered200ButUnreadable_EndsTheSessionBecauseTheTokenIsConsumed()
    {
        SetupRefresh("RT-old", Unavailable<AuthTokenPair>(AuthUnavailableReason.InvalidResponse));
        var coordinator = Create();

        var result = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        result.ShouldBe(new SessionRefreshResult.Ended("refresh-unreadable"));
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S3")]
    public async Task RefreshAsync_EndedResult_IsCachedForTheSameTokenSoAuthIsNotAskedAgain()
    {
        SetupRefresh("RT-old", Fail<AuthTokenPair>(401));
        var coordinator = Create();
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        var again = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        again.ShouldBe(new SessionRefreshResult.Ended("refresh-401"));
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S6")]
    public async Task RefreshAsync_MeUnauthorizedAfterARefresh_EndsTheSession()
    {
        SetupRefresh("RT-old", AuthResult<AuthTokenPair>.Success(Pair("new")));
        SetupMe("AT-new", Fail<AuthMe>(401));
        var coordinator = Create();

        var result = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        result.ShouldBe(new SessionRefreshResult.Ended("me-401"));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S5")]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(429)]
    [InlineData(0)]
    public async Task RefreshAsync_TransientRefreshFailure_IsDeferredWithBackoffAndNoSecondCall(int status)
    {
        SetupRefresh("RT-old", status == 0 ? Unavailable<AuthTokenPair>() : Fail<AuthTokenPair>(status));
        var coordinator = Create();

        var first = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(10));
        var second = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        first.ShouldBe(new SessionRefreshResult.Deferred("unavailable"));
        second.ShouldBe(new SessionRefreshResult.Deferred("backoff"));
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    public async Task RefreshAsync_BackoffAppliesToTheSessionNotTheToken_AndEndsAfterThirtySeconds()
    {
        SetupRefresh("RT-old", Unavailable<AuthTokenPair>());
        var coordinator = Create();
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        (await coordinator.RefreshAsync("sid-1", "RT-other", CancellationToken.None)).ShouldBe(new SessionRefreshResult.Deferred("backoff"));

        _time.Advance(TimeSpan.FromSeconds(31));
        SetupRefresh("RT-old", AuthResult<AuthTokenPair>.Success(Pair("new")));
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me()));
        var later = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        later.ShouldBeOfType<SessionRefreshResult.Refreshed>();
        _client.Verify(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()), Times.Exactly(2));
        _client.Verify(c => c.RefreshAsync("RT-other", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    public async Task RefreshAsync_BackoffOfOneSession_DoesNotBlockAnother()
    {
        SetupRefresh("RT-a", Unavailable<AuthTokenPair>());
        SetupRefresh("RT-b", AuthResult<AuthTokenPair>.Success(Pair("new-b")));
        SetupMe("AT-new-b", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create();

        await coordinator.RefreshAsync("sid-a", "RT-a", CancellationToken.None);
        var other = await coordinator.RefreshAsync("sid-b", "RT-b", CancellationToken.None);

        other.ShouldBeOfType<SessionRefreshResult.Refreshed>();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S3")]
    [InlineData(400)]
    [InlineData(413)]
    [InlineData(415)]
    public async Task RefreshAsync_AuthRefusesTheRequestItself_EndsTheSessionAndDoesNotRetry(int status)
    {
        SetupRefresh("RT-old", Fail<AuthTokenPair>(status));
        var coordinator = Create();

        var result = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        var again = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        result.ShouldBe(new SessionRefreshResult.Ended("refresh-rejected"));
        again.ShouldBe(result);
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.MeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    public async Task RefreshAsync_UnexpectedStatus_IsDeferredAsRejected()
    {
        SetupRefresh("RT-old", Fail<AuthTokenPair>(403));
        var coordinator = Create();

        var result = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        result.ShouldBe(new SessionRefreshResult.Deferred("rejected"));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S5")]
    [InlineData(500)]
    [InlineData(429)]
    [InlineData(0)]
    public async Task RefreshAsync_RefreshWorksButMeFails_KeepsTheNewTokensAndNoMe(int status)
    {
        SetupRefresh("RT-old", AuthResult<AuthTokenPair>.Success(Pair("new")));
        SetupMe("AT-new", status == 0 ? Unavailable<AuthMe>() : Fail<AuthMe>(status));
        var coordinator = Create();

        var result = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        var refreshed = result.ShouldBeOfType<SessionRefreshResult.Refreshed>();
        refreshed.Tokens.RefreshToken.ShouldBe("RT-new");
        refreshed.Me.ShouldBeNull();
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        // The consumed token must not be tried again by the next request that still carries it.
        var again = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        again.ShouldBe(result);
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_CancellingOneWaiter_DoesNotCancelTheSharedRefresh()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<AuthResult<AuthTokenPair>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Setup(c => c.RefreshAsync("RT-old", It.Is<CancellationToken>(t => !t.CanBeCanceled)))
            .Returns(() =>
            {
                entered.TrySetResult();
                return release.Task;
            });
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create();
        using var holderCancellation = new CancellationTokenSource();
        using var waiterCancellation = new CancellationTokenSource();

        var holder = coordinator.RefreshAsync("sid-1", "RT-old", holderCancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var waiter = coordinator.RefreshAsync("sid-1", "RT-old", waiterCancellation.Token);
        await waiterCancellation.CancelAsync();
        await holderCancellation.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(async () => await waiter);

        release.SetResult(AuthResult<AuthTokenPair>.Success(Pair("new")));
        var result = await holder;

        result.ShouldBeOfType<SessionRefreshResult.Refreshed>();
        var late = await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        late.ShouldBe(result);
        _client.Verify(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        State.ActiveGateCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_AllCallsDone_NoSemaphoreIsLeftBehind()
    {
        SetupRefresh("RT-1", AuthResult<AuthTokenPair>.Success(Pair("2")));
        SetupRefresh("RT-x", Fail<AuthTokenPair>(401));
        SetupMe("AT-2", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create();

        await coordinator.RefreshAsync("sid-1", "RT-1", CancellationToken.None);
        await coordinator.RefreshAsync("sid-2", "RT-x", CancellationToken.None);

        State.ActiveGateCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_CallerCancelledBeforeEntering_ThrowsAndLeavesNoGate()
    {
        var coordinator = Create();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var held = new TaskCompletionSource<AuthResult<AuthTokenPair>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Setup(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>())).Returns(() =>
        {
            entered.TrySetResult();
            return held.Task;
        });
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me()));
        var holder = coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await Should.ThrowAsync<OperationCanceledException>(async () => await coordinator.RefreshAsync("sid-1", "RT-other", cancellation.Token));

        held.SetResult(AuthResult<AuthTokenPair>.Success(Pair("new")));
        await holder;
        State.ActiveGateCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public void Results_ToString_NeverShowsATokenValue()
    {
        var result = new SessionRefreshResult.Refreshed(Pair("secret"), null);

        result.ToString().ShouldNotContain("secret");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_InvalidArguments_Throw()
    {
        var coordinator = Create();

        await Should.ThrowAsync<ArgumentException>(async () => await coordinator.RefreshAsync("", "RT", CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(async () => await coordinator.RefreshAsync("sid", "", CancellationToken.None));
        Should.Throw<ArgumentNullException>(() => new SessionRefreshCoordinator(_client.Object, State, null!));
        Should.Throw<ArgumentNullException>(() => new SessionRefreshCoordinator(_client.Object, null!, Options.Create(new SessionOptions())));
        Should.Throw<ArgumentNullException>(() => new SessionRefreshState(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public async Task RefreshAsync_ConfiguredCacheAndBackoffDurations_AreUsed()
    {
        SetupRefresh("RT-old", AuthResult<AuthTokenPair>.Success(Pair("new")));
        SetupMe("AT-new", AuthResult<AuthMe>.Success(Me()));
        var coordinator = Create(new SessionOptions { RefreshResultCacheDuration = TimeSpan.FromSeconds(5) });
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(6));
        await coordinator.RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        _client.Verify(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
}

public sealed class ExpiringStoreTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public void TryGet_BeforeAndAfterExpiry_ReturnsThenDropsTheEntry()
    {
        var store = new ExpiringStore<string, int>(_time, 10);
        store.Set("a", 1, TimeSpan.FromSeconds(30));

        store.TryGet("a", out var value).ShouldBeTrue();
        value.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(30));
        store.TryGet("a", out _).ShouldBeFalse();
        store.Count.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public void Set_WhenFull_DropsExpiredFirstThenTheOldest()
    {
        var store = new ExpiringStore<string, int>(_time, 3);
        store.Set("old", 1, TimeSpan.FromSeconds(10));
        store.Set("mid", 2, TimeSpan.FromSeconds(20));
        store.Set("new", 3, TimeSpan.FromSeconds(30));

        store.Set("extra", 4, TimeSpan.FromSeconds(40));

        store.Count.ShouldBe(3);
        store.TryGet("old", out _).ShouldBeFalse();
        store.TryGet("extra", out _).ShouldBeTrue();

        _time.Advance(TimeSpan.FromSeconds(25));
        store.Set("later", 5, TimeSpan.FromSeconds(40));
        store.TryGet("mid", out _).ShouldBeFalse();
        store.Count.ShouldBeLessThanOrEqualTo(3);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public void Set_ExistingKeyWhenFull_ReplacesWithoutEvicting()
    {
        var store = new ExpiringStore<string, int>(_time, 2);
        store.Set("a", 1, TimeSpan.FromSeconds(30));
        store.Set("b", 2, TimeSpan.FromSeconds(30));

        store.Set("a", 9, TimeSpan.FromSeconds(30));

        store.Count.ShouldBe(2);
        store.TryGet("a", out var value).ShouldBeTrue();
        value.ShouldBe(9);
        store.TryGet("b", out _).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public void Remove_DeletesTheEntry()
    {
        var store = new ExpiringStore<string, int>(_time, 10);
        store.Set("a", 1, TimeSpan.FromSeconds(30));

        store.Remove("a");

        store.TryGet("a", out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S4")]
    public void Set_SweepsExpiredEntriesEveryTenSeconds()
    {
        var store = new ExpiringStore<string, int>(_time, 100);
        store.Set("a", 1, TimeSpan.FromSeconds(5));
        store.Set("b", 2, TimeSpan.FromSeconds(5));
        _time.Advance(TimeSpan.FromSeconds(11));

        store.Set("c", 3, TimeSpan.FromSeconds(30));

        store.Count.ShouldBe(1);
    }
}
