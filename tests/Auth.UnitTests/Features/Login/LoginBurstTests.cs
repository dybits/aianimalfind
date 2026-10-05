using Auth.Api.Features.Login;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace Auth.UnitTests.Features.Login;

/// <summary>
/// A burst of parallel guesses against one account, modelled without threads, timers or real hashing so that it is fully
/// deterministic: every request loads its own copy of the account (like parallel <c>DbContext</c>s, all unlocked), then
/// all of them are held at the attempt gate until the last one has arrived. The reservations are then made in arrival order
/// (the in-memory gate is the twin of the atomic SQL statement) and only afterwards does any request verify a password or
/// answer. That is the interleaving that let a correct guess through when the budget was checked on the loaded copy.
/// </summary>
public sealed class LoginBurstTests : IDisposable
{
    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";
    private const string Wrong = "Not-The-Password-1";

    /// <summary>A fast, deterministic hasher that counts the verifications (the real PBKDF2 is not under test here).</summary>
    private sealed class CountingHasher : IPasswordHasher<AppUser>
    {
        private int _verifications;

        public int Verifications => Volatile.Read(ref _verifications);

        public string HashPassword(AppUser user, string password) => "test-hash:" + password;

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verifications);
            return hashedPassword == "test-hash:" + providedPassword ? PasswordVerificationResult.Success : PasswordVerificationResult.Failed;
        }
    }

    /// <summary>
    /// Holds every reservation until <c>participants</c> requests have arrived, then makes them in arrival order on the real
    /// gate and releases all requests. Until it is armed it passes calls through.
    /// </summary>
    private sealed class ReserveBarrierGate(ILoginAttemptGate inner) : ILoginAttemptGate
    {
        private readonly List<(Guid UserId, DateTimeOffset Now, TaskCompletionSource<AttemptReservation> Result)> _waiting = [];
        private int _participants;

        public int Arrived => _waiting.Count;

        public void Arm(int participants) => _participants = participants;

        public async Task<AttemptReservation> TryReserveAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (_participants == 0)
            {
                return await inner.TryReserveAsync(userId, now, cancellationToken);
            }

            var result = new TaskCompletionSource<AttemptReservation>();
            _waiting.Add((userId, now, result));
            if (_waiting.Count == _participants)
            {
                var batch = _waiting.ToArray();
                _waiting.Clear();
                _participants = 0;

                // All reservations are made first; only then are the requests released (inline, in arrival order).
                var reservations = new List<AttemptReservation>();
                foreach (var (id, at, _) in batch)
                {
                    reservations.Add(await inner.TryReserveAsync(id, at, cancellationToken));
                }

                for (var i = 0; i < batch.Length; i++)
                {
                    batch[i].Result.SetResult(reservations[i]);
                }
            }

            return await result.Task;
        }

        public Task<bool> TryClearAsync(AttemptReservation reservation, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.TryClearAsync(reservation, now, cancellationToken);
    }

    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }
    }

    private sealed record Burst(LoginFixture Fixture, CountingHasher Hasher, int[] Statuses);

    /// <summary>Sends <paramref name="total"/> logins at once; the one at <paramref name="correctAt"/> has the right password.</summary>
    private async Task<Burst> RunBurstAsync(int total, int correctAt, int alreadyFailed = 0)
    {
        var hasher = new CountingHasher();
        ReserveBarrierGate? barrier = null;
        var fixture = new LoginFixture(hasher, gate: identity => barrier = new ReserveBarrierGate(identity.Attempts));
        _disposables.Add(fixture);
        fixture.AllowSessionCreation();
        await fixture.Identity.AddUserAsync(Email, Password);
        for (var i = 0; i < alreadyFailed; i++)
        {
            await fixture.LoginAsync(Email, Wrong);
        }

        var verificationsBefore = hasher.Verifications;
        fixture.Identity.Store.SnapshotPerLookup = true;
        barrier!.Arm(total);

        // Each call runs until it waits at the barrier, so the requests arrive in this order; the last one releases all.
        var requests = new List<Task<Results<Ok<TokenResponse>, ProblemHttpResult>>>();
        for (var i = 0; i < total; i++)
        {
            requests.Add(fixture.LoginAsync(Email, i == correctAt ? Password : Wrong));
        }

        barrier.Arrived.ShouldBe(0, "every request must have reached the gate and been released");
        var results = await Task.WhenAll(requests);

        fixture.Identity.Store.SnapshotPerLookup = false;
        hasher.Verifications.ShouldBe(verificationsBefore + total, "exactly one hash verification per request");
        return new Burst(fixture, hasher, [.. results.Select(StatusOf)]);
    }

    private static int StatusOf(Results<Ok<TokenResponse>, ProblemHttpResult> result) => result.Result switch
    {
        Ok<TokenResponse> ok => ok.StatusCode,
        ProblemHttpResult problem => problem.StatusCode,
        _ => 0,
    };

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_NineteenWrongAndTheCorrectOneLast_NeverReturns200AndLocksTheAccountOnce()
    {
        var burst = await RunBurstAsync(total: 20, correctAt: 19);

        burst.Statuses.ShouldAllBe(status => status == 401);
        burst.Fixture.Identity.Attempts.GrantedAttempts.ShouldBe(5);
        burst.Fixture.Identity.Store.Users.Single().LockoutEnd.ShouldNotBeNull();
        burst.Fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(1);
        burst.Fixture.RefreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_ThirtyGuesses_NeverVerifiesMoreThanTheBudgetAndAnswersEveryRequestWith401()
    {
        var burst = await RunBurstAsync(total: 30, correctAt: 29);

        burst.Statuses.Count(status => status == 401).ShouldBe(30);
        burst.Fixture.Identity.Attempts.GrantedAttempts.ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_AfterTheBurst_TheCorrectPasswordStillGets401UntilTheLockoutEnds()
    {
        var burst = await RunBurstAsync(total: 20, correctAt: 19);

        (await burst.Fixture.LoginAsync(Email, Password)).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(19)]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_CorrectGuessAtAnyPositionBeforeOrAfterTheBudgetIsSpent_NeverReturns200(int correctAt)
    {
        // Positions 0 to 3 get an attempt, but the fifth guess locks the account before their verdict: the clear is refused.
        // Positions 5 and later are refused at the gate.
        var burst = await RunBurstAsync(total: 20, correctAt: correctAt);

        burst.Statuses.ShouldAllBe(status => status == 401);
        burst.Fixture.Identity.Attempts.GrantedAttempts.ShouldBe(5);
        burst.Fixture.Audit.AuditRecords.Count(record => record.Id.Id == 1103).ShouldBe(1);
        burst.Fixture.RefreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_CorrectGuessIsTheFifthAndLastAttemptOfTheBudget_SucceedsOnce()
    {
        // The fifth reservation sets the lock; the same request clears its own lock after the correct password.
        var burst = await RunBurstAsync(total: 20, correctAt: 4);

        burst.Statuses.Count(status => status == 200).ShouldBe(1);
        burst.Statuses[4].ShouldBe(200);
        burst.Fixture.Identity.Attempts.GrantedAttempts.ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_WithinTheBudget_AllRequestsAreEvaluatedAndTheCorrectOneSucceeds()
    {
        var burst = await RunBurstAsync(total: 4, correctAt: 3);

        burst.Statuses.Count(status => status == 200).ShouldBe(1);
        burst.Statuses.Count(status => status == 401).ShouldBe(3);
        burst.Fixture.Identity.Attempts.GrantedAttempts.ShouldBe(4);
        burst.Fixture.Identity.Store.Users.Single().AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task Burst_StartingWithOneFailureAlreadyUsed_StillNeverExceedsTheBudgetOfFive()
    {
        var burst = await RunBurstAsync(total: 12, correctAt: 11, alreadyFailed: 1);

        burst.Statuses.ShouldAllBe(status => status == 401);
        // One attempt was used before the burst, so only four more may be verified.
        (burst.Fixture.Identity.Attempts.GrantedAttempts - 1).ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public async Task SnapshotPerLookup_EachRequest_GetsItsOwnCopyOfTheAccount()
    {
        using var identity = TestIdentity.Create();
        await identity.AddUserAsync(Email, Password);
        identity.Store.SnapshotPerLookup = true;

        var first = await identity.UserManager.FindByEmailAsync(Email);
        var second = await identity.UserManager.FindByEmailAsync(Email);

        first.ShouldNotBeNull().ShouldNotBeSameAs(second);
        first.Id.ShouldBe(second!.Id);
        first.ShouldNotBeSameAs(identity.Store.Users.Single());
    }
}
