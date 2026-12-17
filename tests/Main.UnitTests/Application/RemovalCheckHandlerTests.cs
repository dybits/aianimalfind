using Main.Application.Abstractions;
using Main.Application.Removal;
using Main.Application.Results;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>The read-only removal check (FEAT-040, ADR-0043): the order of the reasons, the lock first, nothing asked without it.</summary>
public sealed class RemovalCheckHandlerTests
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");

    private readonly Mock<IRemovalCheckStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly List<string> _calls = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RemovalCheckHandler Handler() => new(_store.Object, _unitOfWork.Object, new FakeLogger<RemovalCheckHandler>());

    private void Setup(bool lockGranted = true, bool listing = false, bool request = false, bool verified = false)
    {
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                _calls.Add("begin");
                var commit = await operation(token);
                _calls.Add(commit ? "commit" : "rollback");
            });
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_user, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _calls.Add("lock");
                return Task.FromResult(lockGranted);
            });
        _store.Setup(s => s.HasListingAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Record("listing", listing));
        _store.Setup(s => s.HasContactRequestAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Record("request", request));
        _store.Setup(s => s.IsVerifiedInMainAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Record("verified", verified));
    }

    private Task<bool> Record(string name, bool value)
    {
        _calls.Add(name);
        return Task.FromResult(value);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public async Task NothingFound_IsKeepFalseWithReasonNone()
    {
        Setup();

        var result = await Handler().HandleAsync(_user, Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(new RemovalCheckResult(false, RemovalKeepReason.None));
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData(true, false, false, RemovalKeepReason.Listing)]
    [InlineData(false, true, false, RemovalKeepReason.ContactRequest)]
    [InlineData(false, false, true, RemovalKeepReason.VerifiedInMain)]
    public async Task EachReasonAlone_IsKeepTrueWithThatReason(bool listing, bool request, bool verified, RemovalKeepReason reason)
    {
        Setup(listing: listing, request: request, verified: verified);

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ShouldBe(new RemovalCheckResult(true, reason));
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData(true, true, true, RemovalKeepReason.Listing)]
    [InlineData(true, false, true, RemovalKeepReason.Listing)]
    [InlineData(false, true, true, RemovalKeepReason.ContactRequest)]
    [InlineData(true, true, false, RemovalKeepReason.Listing)]
    public async Task SeveralReasons_AnswerTheFirstInTheOrderListingRequestVerified(bool listing, bool request, bool verified, RemovalKeepReason reason)
    {
        Setup(listing: listing, request: request, verified: verified);

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ShouldBe(new RemovalCheckResult(true, reason));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task TheLock_IsTakenFirst_InsideTheTransaction_BeforeAnyRead_AndTheTransactionIsRolledBack()
    {
        Setup();

        await Handler().HandleAsync(_user, Ct);

        _calls.ShouldBe(["begin", "lock", "listing", "request", "verified", "rollback"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task ALockThatIsNotGranted_Is409TryAgain_AndTheStoreIsNeverAsked()
    {
        Setup(lockGranted: false, listing: false);

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
        _calls.ShouldBe(["begin", "lock", "rollback"]);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task AFailingRead_IsUnavailable_NeverAnAnswerOfKeepFalse()
    {
        Setup();
        _store.Setup(s => s.HasContactRequestAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task ACancelledCall_Propagates()
    {
        Setup();
        _store.Setup(s => s.HasListingAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Handler().HandleAsync(_user, Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task AnEmptyUserId_IsInvalid_AndNothingIsCalled()
    {
        var result = await Handler().HandleAsync(Guid.Empty, Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        _unitOfWork.VerifyNoOtherCalls();
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task ARetriedTransaction_StartsFromNothing()
    {
        Setup();
        var attempts = 0;
        _store.Setup(s => s.HasListingAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Task.FromResult(attempts++ == 0));
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                await operation(token);
                await operation(token);
            });

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ShouldBe(new RemovalCheckResult(false, RemovalKeepReason.None));
    }
}
