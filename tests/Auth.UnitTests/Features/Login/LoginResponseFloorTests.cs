using Auth.Api.Features.Login;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Features.Login;

/// <summary>
/// Every 200 and 401 of a login is held until the minimum response time has passed, on the (fake) clock, so the duration
/// does not depend on the outcome. The tests drive the fake clock tick by tick.
/// </summary>
public sealed class LoginResponseFloorTests : IDisposable
{
    private static readonly TimeSpan _floor = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan _oneTick = TimeSpan.FromTicks(1);

    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";
    private const string Wrong = "Not-The-Password-1";

    private readonly LoginFixture _fixture = new(floor: _floor);

    public LoginResponseFloorTests()
    {
        _fixture.AllowSessionCreation();
        _fixture.Identity.AddUserAsync(Email, Password).GetAwaiter().GetResult();
    }

    public void Dispose() => _fixture.Dispose();

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            await Task.Yield();
        }
    }

    /// <summary>Starts a login, checks that it is held until exactly the floor and returns its result.</summary>
    private async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> LoginHeldUntilTheFloorAsync(string email, string password)
    {
        var login = _fixture.LoginAsync(email, password);
        await SettleAsync();
        login.IsCompleted.ShouldBeFalse("the response must wait for the floor even though the work is done");

        _fixture.Time.Advance(_floor - _oneTick);
        await SettleAsync();
        login.IsCompleted.ShouldBeFalse("one tick before the floor the response must still be held");

        _fixture.Time.Advance(_oneTick);
        return await login.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    /// <summary>A password hasher whose verification takes the given amount of fake time (a slow login).</summary>
    private static Mock<IPasswordHasher<AppUser>> SlowHasher(Func<FakeTimeProvider?> time, TimeSpan duration)
    {
        var hasher = new Mock<IPasswordHasher<AppUser>>();
        hasher.Setup(h => h.HashPassword(It.IsAny<AppUser>(), It.IsAny<string>())).Returns("dummy-hash");
        hasher.Setup(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), It.IsAny<string>(), It.IsAny<string>()))
            .Returns(() =>
            {
                time()?.Advance(duration);
                return PasswordVerificationResult.Failed;
            });
        return hasher;
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task UnknownEmail_Answers401OnlyAtTheFloor()
    {
        var result = await LoginHeldUntilTheFloorAsync("nobody@example.com", Password);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task LockedAccount_Answers401OnlyAtTheFloor()
    {
        _fixture.Identity.Store.Users.Single().LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);

        var result = await LoginHeldUntilTheFloorAsync(Email, Password);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task WrongPassword_Answers401OnlyAtTheFloor()
    {
        var result = await LoginHeldUntilTheFloorAsync(Email, Wrong);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task WrongPasswordThatLocksTheAccount_Answers401OnlyAtTheFloor()
    {
        _fixture.Identity.Store.Users.Single().AccessFailedCount = 4;

        var result = await LoginHeldUntilTheFloorAsync(Email, Wrong);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _fixture.Identity.Store.Users.Single().LockoutEnd.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task SuccessfulLogin_Answers200OnlyAtTheFloor()
    {
        var result = await LoginHeldUntilTheFloorAsync(Email, Password);

        result.Result.ShouldBeOfType<Ok<TokenResponse>>().StatusCode.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task EveryOutcome_TakesTheSameFakeTime()
    {
        var elapsed = new List<TimeSpan>();
        foreach (var (email, password) in new[] { ("nobody@example.com", Password), (Email, Wrong), (Email, Password) })
        {
            var started = _fixture.Time.GetTimestamp();
            await LoginHeldUntilTheFloorAsync(email, password);
            elapsed.Add(_fixture.Time.GetElapsedTime(started));
        }

        elapsed.ShouldAllBe(duration => duration == _floor);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task LoginSlowerThanTheFloor_GetsNoExtraDelayAndIsLoggedAndCounted()
    {
        FakeTimeProvider? time = null;
        using var slow = new LoginFixture(SlowHasher(() => time, TimeSpan.FromMilliseconds(450)).Object, _floor);
        time = slow.Time;
        using var floorExceeded = slow.Audit.Collect("auth.login.floor_exceeded");

        var result = await slow.LoginAsync("nobody@example.com", Password).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        var warning = slow.LoginLogger.Collector.GetSnapshot().ShouldHaveSingleItem();
        warning.Id.Id.ShouldBe(3103);
        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldContain("450");
        warning.Message.ShouldNotContain("nobody@example.com");
        floorExceeded.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task LoginTakingExactlyTheFloor_GetsNoExtraDelayAndNoWarning()
    {
        FakeTimeProvider? time = null;
        using var exact = new LoginFixture(SlowHasher(() => time, _floor).Object, _floor);
        time = exact.Time;

        var result = await exact.LoginAsync("nobody@example.com", Password).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        exact.LoginLogger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task FastLogin_WritesNoFloorWarning()
    {
        await LoginHeldUntilTheFloorAsync(Email, Password);

        _fixture.LoginLogger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task CancellationWhileWaiting_StopsTheWait()
    {
        using var cancellation = new CancellationTokenSource();
        var login = _fixture.Handler.HandleAsync(new LoginRequest(Email, Wrong), cancellation.Token);
        await SettleAsync();
        login.IsCompleted.ShouldBeFalse();

        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(async () => await login.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task AlreadyCancelledRequest_NeverStartsTheWork()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _fixture.Handler.HandleAsync(new LoginRequest(Email, Wrong), cancellation.Token));
    }
}
