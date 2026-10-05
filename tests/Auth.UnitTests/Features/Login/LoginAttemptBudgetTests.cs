using Auth.Api.Features.Login;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Moq;

namespace Auth.UnitTests.Features.Login;

/// <summary>
/// The failed-attempt budget is spent atomically before the password is verified. These tests run the real handler over
/// the in-memory twin of the SQL gate (the SQL itself is verified against SQL Server LocalDB), including bursts in which
/// every request has loaded its own copy of the account.
/// </summary>
public sealed class LoginAttemptBudgetTests : IDisposable
{
    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";
    private const string Wrong = "Not-The-Password-1";

    private readonly LoginFixture _fixture = new();

    public LoginAttemptBudgetTests()
    {
        _fixture.AllowSessionCreation();
        _fixture.Identity.AddUserAsync(Email, Password).GetAwaiter().GetResult();
    }

    public void Dispose() => _fixture.Dispose();

    private AppUser Stored => _fixture.Identity.Store.Users.Single();

    private async Task<int> StatusAsync(string password)
    {
        var result = await _fixture.LoginAsync(Email, password);
        return result.Result switch
        {
            Ok<TokenResponse> ok => ok.StatusCode,
            ProblemHttpResult problem => problem.StatusCode,
            _ => 0,
        };
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Reserve_FourWrongPasswords_EachSpendOneAttemptWithoutLocking()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            (await StatusAsync(Wrong)).ShouldBe(401);
        }

        Stored.AccessFailedCount.ShouldBe(4);
        Stored.LockoutEnd.ShouldBeNull();
        _fixture.Identity.Attempts.GrantedAttempts.ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Reserve_FifthAttempt_LocksTheAccountInTheSameStepAndWritesOneLockoutEvent()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await StatusAsync(Wrong);
        }

        Stored.LockoutEnd.ShouldNotBeNull();
        Stored.AccessFailedCount.ShouldBe(0);
        _fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Reserve_AfterTheLock_FurtherAttemptsAreRefusedAndWriteNothing()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await StatusAsync(Wrong);
        }

        var lockedUntil = Stored.LockoutEnd;
        var grantedBefore = _fixture.Identity.Attempts.GrantedAttempts;

        (await StatusAsync(Password)).ShouldBe(401);
        (await StatusAsync(Wrong)).ShouldBe(401);

        Stored.LockoutEnd.ShouldBe(lockedUntil);
        _fixture.Identity.Attempts.GrantedAttempts.ShouldBe(grantedBefore);
        _fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Reserve_CorrectPasswordAsTheLastAttemptOfTheBudget_SucceedsAndRemovesTheLockItSet()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await StatusAsync(Wrong);
        }

        (await StatusAsync(Password)).ShouldBe(200);

        Stored.LockoutEnd.ShouldBeNull();
        Stored.AccessFailedCount.ShouldBe(0);
        _fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(0);
        (await StatusAsync(Wrong)).ShouldBe(401);
        Stored.AccessFailedCount.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Reserve_ThenAStaleIdentityUpdate_FailsWithConcurrencyAndTheLockSurvives()
    {
        // A copy of the account loaded before the lock was set (for example by a parallel request or a password change).
        _fixture.Identity.Store.SnapshotPerLookup = true;
        var stale = await _fixture.Identity.UserManager.FindByEmailAsync(Email);
        _fixture.Identity.Store.SnapshotPerLookup = false;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await StatusAsync(Wrong);
        }

        var lockedUntil = Stored.LockoutEnd;
        lockedUntil.ShouldNotBeNull();

        var result = await _fixture.Identity.UserManager.UpdateAsync(stale!);

        result.Succeeded.ShouldBeFalse();
        result.Errors.Single().Code.ShouldBe("ConcurrencyFailure");
        Stored.LockoutEnd.ShouldBe(lockedUntil);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Clear_ThenAStaleIdentityUpdate_FailsWithConcurrency()
    {
        await StatusAsync(Wrong);
        _fixture.Identity.Store.SnapshotPerLookup = true;
        var stale = await _fixture.Identity.UserManager.FindByEmailAsync(Email);
        _fixture.Identity.Store.SnapshotPerLookup = false;

        (await StatusAsync(Password)).ShouldBe(200);

        (await _fixture.Identity.UserManager.UpdateAsync(stale!)).Succeeded.ShouldBeFalse();
        Stored.AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "US-6/S3")]
    public async Task Clear_CorrectPassword_ResetsTheCounter()
    {
        await StatusAsync(Wrong);
        await StatusAsync(Wrong);
        Stored.AccessFailedCount.ShouldBe(2);

        (await StatusAsync(Password)).ShouldBe(200);

        Stored.AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "US-6/S2")]
    public async Task Reserve_AfterTheLockoutEnded_GivesAFreshBudget()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await StatusAsync(Wrong);
        }

        Stored.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(-1);

        (await StatusAsync(Password)).ShouldBe(200);
        Stored.AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Handle_Success_DetachesTheAccountEntryBeforeTheRefreshSessionIsSaved()
    {
        (await StatusAsync(Password)).ShouldBe(200);

        _fixture.Identity.Detacher.Detached.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Handle_Failures_NeverDetachAnythingOrStartASession()
    {
        await StatusAsync(Wrong);

        _fixture.Identity.Detacher.Detached.ShouldBe(0);
        _fixture.RefreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Handle_CorrectPasswordButTheAccountWasLockedInTheMeantime_Returns401WithoutASession()
    {
        // A parallel request spent the last attempt between this request's reservation and the clearing of its attempt.
        var gate = new Mock<ILoginAttemptGate>(MockBehavior.Strict);
        gate.Setup(g => g.TryReserveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateTimeOffset _, CancellationToken _) => new AttemptReservation(id, true, false, null));
        gate.Setup(g => g.TryClearAsync(It.IsAny<AttemptReservation>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        using var fixture = new LoginFixture(gate: _ => gate.Object);
        await fixture.Identity.AddUserAsync(Email, Password);

        var result = await fixture.LoginAsync(Email, Password);

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
        fixture.Identity.Detacher.Detached.ShouldBe(0);
        fixture.RefreshTokens.VerifyNoOtherCalls();
        fixture.Audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("LockedOut");
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Handle_CorrectPasswordButTheAccountWasLockedInTheMeantime_AnswersAtTheFloorLikeEveryOtherOutcome()
    {
        var floor = TimeSpan.FromMilliseconds(300);
        var gate = new Mock<ILoginAttemptGate>(MockBehavior.Strict);
        gate.Setup(g => g.TryReserveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateTimeOffset _, CancellationToken _) => new AttemptReservation(id, true, false, null));
        gate.Setup(g => g.TryClearAsync(It.IsAny<AttemptReservation>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        using var fixture = new LoginFixture(floor: floor, gate: _ => gate.Object);
        await fixture.Identity.AddUserAsync(Email, Password);

        var login = fixture.LoginAsync(Email, Password);
        for (var i = 0; i < 5; i++)
        {
            await Task.Yield();
        }

        login.IsCompleted.ShouldBeFalse();
        fixture.Time.Advance(floor - TimeSpan.FromTicks(1));
        await Task.Yield();
        login.IsCompleted.ShouldBeFalse();
        fixture.Time.Advance(TimeSpan.FromTicks(1));

        (await login.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).Result
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }
}
