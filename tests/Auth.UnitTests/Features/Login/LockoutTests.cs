using Auth.Api.Features.Login;
using Auth.Infrastructure.Audit;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.UnitTests.Features.Login;

/// <summary>
/// Lockout through the login handler and a real <c>UserManager</c> (Identity semantics: 5 consecutive failures, 15
/// minutes). Whether the lockout end follows <c>TimeProvider</c> is recorded in <see cref="LockoutEnd_Expiry_IsMeasuredAgainstTheSystemClockNotTimeProvider"/>.
/// </summary>
public sealed class LockoutTests : IDisposable
{
    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";
    private const string Wrong = "Not-The-Password-1";

    private readonly LoginFixture _fixture = new();

    public LockoutTests()
    {
        _fixture.AllowSessionCreation();
        _fixture.Identity.AddUserAsync(Email, Password).GetAwaiter().GetResult();
    }

    public void Dispose() => _fixture.Dispose();

    private async Task FailAsync(string email, int times)
    {
        for (var attempt = 0; attempt < times; attempt++)
        {
            (await _fixture.LoginAsync(email, Wrong)).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        }
    }

    private async Task<int> StatusOfAsync(string email, string password)
    {
        var result = await _fixture.LoginAsync(email, password);
        return result.Result switch
        {
            Ok<TokenResponse> ok => ok.StatusCode,
            ProblemHttpResult problem => problem.StatusCode,
            _ => 0,
        };
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Login_FiveWrongPasswords_LocksTheAccountEvenForTheCorrectPassword()
    {
        await FailAsync(Email, 5);

        (await StatusOfAsync(Email, Password)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Login_FourWrongPasswords_DoNotLockTheAccount()
    {
        await FailAsync(Email, 4);

        (await StatusOfAsync(Email, Password)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Login_FifthFailure_LocksForFifteenMinutesAndWritesOneLockoutEvent()
    {
        await FailAsync(Email, 5);

        var user = _fixture.Identity.Store.Users.Single();
        user.LockoutEnd.ShouldNotBeNull().ShouldBeInRange(DateTimeOffset.UtcNow.AddMinutes(14), DateTimeOffset.UtcNow.AddMinutes(16));
        _fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(1);
        _fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1102).ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Login_WhileLocked_FurtherAttemptsDoNotExtendTheLockout()
    {
        await FailAsync(Email, 5);
        var lockedUntil = _fixture.Identity.Store.Users.Single().LockoutEnd;

        await FailAsync(Email, 3);

        _fixture.Identity.Store.Users.Single().LockoutEnd.ShouldBe(lockedUntil);
        _fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-6/S2")]
    public async Task Login_AfterTheLockoutHasExpired_WithTheCorrectPasswordSucceeds()
    {
        await FailAsync(Email, 5);
        (await StatusOfAsync(Email, Password)).ShouldBe(401);

        _fixture.Identity.Store.Users.Single().LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(-1);

        (await StatusOfAsync(Email, Password)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "US-6/S2")]
    public async Task LockoutEnd_Expiry_IsMeasuredAgainstTheSystemClockNotTimeProvider()
    {
        // Characterisation of ASP.NET Core Identity in .NET 10: advancing the fake clock must not end a lockout, which is
        // why the expiry tests above move LockoutEnd into the past instead.
        await FailAsync(Email, 5);

        _fixture.Time.Advance(TimeSpan.FromMinutes(16));

        (await StatusOfAsync(Email, Password)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "US-6/S3")]
    public async Task Login_SuccessResetsTheFailureCounter()
    {
        await FailAsync(Email, 4);
        (await StatusOfAsync(Email, Password)).ShouldBe(200);

        await FailAsync(Email, 1);

        _fixture.Identity.Store.Users.Single().AccessFailedCount.ShouldBe(1);
        (await StatusOfAsync(Email, Password)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "US-6/S6")]
    public async Task Login_LockoutOfOneAccount_DoesNotAffectAnotherUser()
    {
        await _fixture.Identity.AddUserAsync("ben@example.com", Password);
        await FailAsync(Email, 5);

        (await StatusOfAsync("ben@example.com", Password)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "US-6/S6")]
    public async Task Login_FailuresOfOneAccount_DoNotCountForAnother()
    {
        await _fixture.Identity.AddUserAsync("ben@example.com", Password);

        await FailAsync(Email, 4);
        await FailAsync("ben@example.com", 4);

        (await StatusOfAsync("ben@example.com", Password)).ShouldBe(200);
        (await StatusOfAsync(Email, Password)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Login_LockedAccount_ResponseIsTheSameGenericProblemAsAWrongPassword()
    {
        var wrong = (await _fixture.LoginAsync(Email, Wrong)).Result.ShouldBeOfType<ProblemHttpResult>();
        await FailAsync(Email, 4);

        var locked = (await _fixture.LoginAsync(Email, Password)).Result.ShouldBeOfType<ProblemHttpResult>();

        locked.StatusCode.ShouldBe(wrong.StatusCode);
        locked.ProblemDetails.Detail.ShouldBe(wrong.ProblemDetails.Detail);
        locked.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
    }
}
