using Auth.Infrastructure.Google;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Google;

/// <summary>
/// The rules of the replay ledger over a strict mock of its database operations. The SQL itself (primary key, the
/// <c>DELETE TOP</c>) is verified manually: Session GA step GA4 (replay).
/// </summary>
public sealed class GoogleSignInRedemptionStoreTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] _hash = GoogleSignInRedemptionPolicy.HashVerifier(TestGoogleTokens.Verifier);

    private readonly Mock<IGoogleSignInRedemptionLedger> _ledger = new(MockBehavior.Strict);
    private readonly Mock<IUniqueConstraintDetector> _detector = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(_now);
    private readonly GoogleSignInRedemptionStore _store;

    public GoogleSignInRedemptionStoreTests()
    {
        _store = new GoogleSignInRedemptionStore(_ledger.Object, _detector.Object, _time);
    }

    private Task<bool> RedeemAsync(byte[]? hash = null) =>
        _store.TryRedeemAsync(hash ?? _hash, _now.AddMinutes(6), TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_FirstTime_DeletesAtMostOneHundredExpiredRowsThenInsertsTheHashAndReturnsTrue()
    {
        var order = new List<string>();
        GoogleSignInRedemption? inserted = null;
        _ledger.Setup(l => l.DeleteExpiredAsync(_now - GoogleSignInRedemptionStore.CleanupGrace, 100, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("delete"))
            .Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>()))
            .Callback((GoogleSignInRedemption row, CancellationToken _) =>
            {
                order.Add("insert");
                inserted = row;
            })
            .Returns(Task.CompletedTask);

        (await RedeemAsync()).ShouldBeTrue();

        order.ShouldBe(["delete", "insert"]);
        var row = inserted.ShouldNotBeNull();
        row.Nonce.ShouldBe(_hash);
        row.Nonce.Length.ShouldBe(32);
        row.RedeemedAt.ShouldBe(_now);
        row.ExpiresAt.ShouldBe(_now.AddMinutes(6));
        GoogleSignInRedemptionStore.MaxCleanupRows.ShouldBe(100);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_CleanupCutoff_IsNowMinusTheGraceSoARowThatJustExpiredStillGuardsItsProof()
    {
        // A proof validated at the very end of its life (now1 == ExpiresAt) must still find its row when a later request,
        // with a later now2, runs its cleanup: the cutoff lies one minute behind that request's now.
        DateTimeOffset? cutoff = null;
        _ledger.Setup(l => l.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback((DateTimeOffset before, int _, CancellationToken _) => cutoff = before)
            .Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var expiresAt = _now;
        _time.Advance(TimeSpan.FromSeconds(5));

        await _store.TryRedeemAsync(_hash, _now.AddMinutes(6), TestContext.Current.CancellationToken);

        GoogleSignInRedemptionStore.CleanupGrace.ShouldBe(TimeSpan.FromMinutes(1));
        cutoff.ShouldBe(_time.GetUtcNow() - TimeSpan.FromMinutes(1));
        cutoff.ShouldNotBeNull().ShouldBeLessThan(expiresAt, "the row that expired 5 seconds ago is not deleted yet");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_SameProofAgain_PrimaryKeyViolationMeansReplayAndReturnsFalse()
    {
        var duplicate = new DbUpdateException("duplicate key", new InvalidOperationException("2627"));
        _ledger.Setup(l => l.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>())).ThrowsAsync(duplicate);
        _detector.Setup(d => d.IsUniqueViolation(duplicate)).Returns(true);

        (await RedeemAsync()).ShouldBeFalse();

        _detector.Verify(d => d.IsUniqueViolation(duplicate), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_AnotherDatabaseFailure_IsNotMistakenForAReplay()
    {
        var failure = new DbUpdateException("deadlock victim", new InvalidOperationException("1205"));
        _ledger.Setup(l => l.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        _detector.Setup(d => d.IsUniqueViolation(failure)).Returns(false);

        (await Should.ThrowAsync<DbUpdateException>(() => RedeemAsync())).ShouldBeSameAs(failure);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_NonDatabaseFailureOfTheInsert_Propagates()
    {
        _ledger.Setup(l => l.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        await Should.ThrowAsync<TimeoutException>(() => RedeemAsync());
        _detector.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_CleanupFails_NothingIsInsertedAndTheFailurePropagates()
    {
        _ledger.Setup(l => l.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        await Should.ThrowAsync<TimeoutException>(() => RedeemAsync());

        _ledger.Verify(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_HashThatIsNotThirtyTwoBytes_IsRefusedBeforeAnyDatabaseCall(int length)
    {
        await Should.ThrowAsync<ArgumentException>(() => RedeemAsync(new byte[length]));

        _ledger.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_NullHash_IsRefused()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _store.TryRedeemAsync(null!, _now, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_PassesTheCancellationTokenToBothDatabaseCalls()
    {
        using var source = new CancellationTokenSource();
        _ledger.Setup(l => l.DeleteExpiredAsync(_now - GoogleSignInRedemptionStore.CleanupGrace, 100, source.Token)).Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), source.Token)).Returns(Task.CompletedTask);

        (await _store.TryRedeemAsync(_hash, _now.AddMinutes(6), source.Token)).ShouldBeTrue();

        _ledger.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TryRedeem_TheStoredRowNeverContainsTheVerifierOnlyItsHash()
    {
        GoogleSignInRedemption? inserted = null;
        _ledger.Setup(l => l.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _ledger.Setup(l => l.InsertAsync(It.IsAny<GoogleSignInRedemption>(), It.IsAny<CancellationToken>()))
            .Callback((GoogleSignInRedemption row, CancellationToken _) => inserted = row)
            .Returns(Task.CompletedTask);

        await RedeemAsync();

        typeof(GoogleSignInRedemption).GetProperties().Select(property => property.Name).Order().ShouldBe(["ExpiresAt", "Nonce", "RedeemedAt"]);
        inserted.ShouldNotBeNull().Nonce.ShouldNotBe(System.Text.Encoding.UTF8.GetBytes(TestGoogleTokens.Verifier));
    }
}
