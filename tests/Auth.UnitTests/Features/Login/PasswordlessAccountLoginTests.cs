using Auth.Api.Features.Login;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Moq;

namespace Auth.UnitTests.Features.Login;

/// <summary>
/// An account without a password (created by Google sign-in, or whose password was removed by the Google link) goes the
/// unknown-email path of the login: the same 401, the same single dummy-hash verification, the same minimum duration and
/// no attempt spent from the budget of the account (FEAT-003, US-1 scenario 7).
/// </summary>
public sealed class PasswordlessAccountLoginTests : IDisposable
{
    private const string StoredHash = "stored-hash";
    private const string DummyHash = "dummy-hash";
    private const string GoogleOnlyEmail = "anna.k@gmail.com";
    private const string Password = "Sunny-Meadow-42";
    private static readonly TimeSpan _floor = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan _oneTick = TimeSpan.FromTicks(1);

    private readonly Mock<IPasswordHasher<AppUser>> _hasher = new(MockBehavior.Strict);
    private readonly Mock<ILoginAttemptGate> _gate = new(MockBehavior.Strict);
    private readonly LoginFixture _fixture;

    public PasswordlessAccountLoginTests()
    {
        _hasher.Setup(h => h.HashPassword(It.IsAny<AppUser>(), It.IsAny<string>())).Returns(DummyHash);
        _hasher.Setup(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), DummyHash, It.IsAny<string>())).Returns(PasswordVerificationResult.Failed);
        _hasher.Setup(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), StoredHash, It.IsAny<string>())).Returns(PasswordVerificationResult.Failed);

        _fixture = new LoginFixture(_hasher.Object, _floor, _ => _gate.Object);
        Seed(GoogleOnlyEmail, passwordHash: null);
    }

    public void Dispose() => _fixture.Dispose();

    private AppUser Seed(string email, string? passwordHash, DateTimeOffset? lockedUntil = null)
    {
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            NormalizedUserName = email.ToUpperInvariant(),
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            PasswordHash = passwordHash,
            SecurityStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true,
            LockoutEnd = lockedUntil,
        };
        _fixture.Identity.Store.Seed(user, RoleNames.User);
        return user;
    }

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            await Task.Yield();
        }
    }

    private async Task<ProblemHttpResult> LoginHeldUntilTheFloorAsync(string email, string password)
    {
        var login = _fixture.LoginAsync(email, password);
        await SettleAsync();
        login.IsCompleted.ShouldBeFalse("the response must wait for the floor");

        _fixture.Time.Advance(_floor - _oneTick);
        await SettleAsync();
        login.IsCompleted.ShouldBeFalse("one tick before the floor the response must still be held");

        _fixture.Time.Advance(_oneTick);
        var result = await login.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        return result.Result.ShouldBeOfType<ProblemHttpResult>();
    }

    private int Verifications() =>
        _hasher.Invocations.Count(invocation => invocation.Method.Name == nameof(IPasswordHasher<AppUser>.VerifyHashedPassword));

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_AccountWithoutPassword_HasTheSameStatusTitleTypeAndBodyAsAnUnknownEmail()
    {
        var unknown = await LoginHeldUntilTheFloorAsync("nobody@gmail.com", Password);
        var passwordless = await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        passwordless.StatusCode.ShouldBe(401);
        passwordless.StatusCode.ShouldBe(unknown.StatusCode);
        passwordless.ProblemDetails.Title.ShouldBe(unknown.ProblemDetails.Title);
        passwordless.ProblemDetails.Type.ShouldBe(unknown.ProblemDetails.Type);
        passwordless.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
        passwordless.ProblemDetails.Detail.ShouldBe(unknown.ProblemDetails.Detail);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_AccountWithoutPassword_IsHeldUntilTheMinimumResponseTimeLikeAnyOtherFailure()
    {
        var problem = await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        problem.StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_AccountWithoutPassword_VerifiesExactlyOnceAgainstTheDummyHash()
    {
        await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        Verifications().ShouldBe(1);
        _hasher.Verify(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), DummyHash, Password), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_AccountWithoutPassword_NeverSpendsAnAttemptFromTheBudget()
    {
        await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        // The strict gate mock has no setup: any TryReserveAsync / TryClearAsync call would have thrown.
        _gate.VerifyNoOtherCalls();
        _fixture.Identity.Store.Users.Single().AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_LockedAccountWithoutPassword_StillTakesThePasswordlessPathAndNeverTheLockedPath()
    {
        _fixture.Identity.Store.Users.Single().LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);

        await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        _fixture.Audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain(nameof(LoginFailureReason.NoPassword));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_AccountWithoutPassword_WritesAuditEvent1102WithReasonNoPasswordAndTheMaskedEmail()
    {
        await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        var record = _fixture.Audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1102);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain("Reason=NoPassword");
        record.Message.ShouldContain("a***@gmail.com");
        record.Message.ShouldContain(_fixture.Identity.Store.Users.Single().Id.ToString());
        record.Message.ShouldNotContain(GoogleOnlyEmail);
        record.Message.ShouldNotContain(Password);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task Login_AccountWithoutPassword_NeverStartsARefreshSession()
    {
        await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        // The refresh-token service of the fixture is a strict mock without setups: a session would have thrown.
        _fixture.RefreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Login_AccountWhosePasswordWasRemovedByTheGoogleLink_ReturnsTheGeneric401()
    {
        var user = _fixture.Identity.Store.Users.Single();
        user.PasswordHash = StoredHash;
        await _fixture.Identity.UserManager.RemovePasswordAsync(user);

        var problem = await LoginHeldUntilTheFloorAsync(GoogleOnlyEmail, Password);

        problem.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
    }
}
