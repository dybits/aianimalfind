using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Erasure;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>One delivery attempt and its bookkeeping on the <c>UserErasures</c> row (FEAT-010 US-2).</summary>
public sealed class MainErasureDeliveryTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IMainErasureClient> _client = new(MockBehavior.Strict);
    private readonly Mock<IPendingErasureStore> _rows = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly List<string> _journal = [];
    private readonly Mock<IDeletionConfirmationSignal> _signal = new(MockBehavior.Strict);

    public void Dispose() => _audit.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainErasureDelivery Delivery() => new(_client.Object, _rows.Object, _audit.Audit, Options.Create(ErasureTestOptions.Valid()), _signal.Object, _time);

    private void RowHasAttempts(int attempts) =>
        _rows.Setup(r => r.GetPendingAsync(_user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PendingErasure(_user, attempts, _time.GetUtcNow().AddHours(-3)));

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task TryDeliver_MainConfirms_MarksTheRowDoneAndLogsTheConfirmation()
    {
        RowHasAttempts(2);
        _client.Setup(c => c.EraseAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(MainErasureResult.Ok(2, 0));
        _rows.Setup(r => r.MarkDoneAsync(_user, _time.GetUtcNow(), It.IsAny<CancellationToken>())).Callback(() => _journal.Add("mark-done")).Returns(Task.CompletedTask);
        _signal.Setup(s => s.Notify()).Callback(() => _journal.Add("signal"));

        (await Delivery().TryDeliverAsync(_user, Ct)).ShouldBeTrue();

        _journal.ShouldBe(["mark-done", "signal"], "the dispatcher is woken after the completion transaction, once");

        _rows.Verify(r => r.MarkDoneAsync(_user, _time.GetUtcNow(), It.IsAny<CancellationToken>()), Times.Once);
        var record = _audit.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1603);
        record.Message.ShouldContain(_user.ToString());
        record.Message.ShouldContain("Attempts=3");
    }

    [Theory]
    [InlineData(0, 1, DeliveryFailureKind.Timeout)]
    [InlineData(1, 5, DeliveryFailureKind.Unreachable)]
    [InlineData(2, 30, DeliveryFailureKind.HttpStatus)]
    [InlineData(5, 720, DeliveryFailureKind.Refused)]
    [InlineData(80, 720, DeliveryFailureKind.HttpStatus)]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task TryDeliver_Failure_CountsTheAttemptAndSchedulesTheNextBackoffStep(int previousAttempts, int expectedMinutes, DeliveryFailureKind kind)
    {
        RowHasAttempts(previousAttempts);
        _client.Setup(c => c.EraseAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(MainErasureResult.Failed(kind));
        _rows.Setup(r => r.RecordFailureAsync(_user, kind, _time.GetUtcNow().AddMinutes(expectedMinutes), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        (await Delivery().TryDeliverAsync(_user, Ct)).ShouldBeFalse();

        _rows.Verify(r => r.RecordFailureAsync(_user, kind, _time.GetUtcNow().AddMinutes(expectedMinutes), It.IsAny<CancellationToken>()), Times.Once);
        _rows.Verify(r => r.MarkDoneAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        var record = _audit.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(3601);
        record.Message.ShouldContain($"Attempt={previousAttempts + 1}");
        record.Message.ShouldContain($"FailureKind={kind}");
        record.Message.ShouldContain($"NextAttemptInSeconds={expectedMinutes * 60}");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task TryDeliver_NoPendingRow_IsDoneAndCallsMainNever()
    {
        _rows.Setup(r => r.GetPendingAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync((PendingErasure?)null);

        (await Delivery().TryDeliverAsync(_user, Ct)).ShouldBeTrue();

        _client.VerifyNoOtherCalls();
        _audit.Logs.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public async Task TryDeliver_MainConfirmsButTheRowCannotBeUpdated_ThrowsSoTheCallerKeepsItPending()
    {
        RowHasAttempts(0);
        _client.Setup(c => c.EraseAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(MainErasureResult.Ok(0, 0));
        _rows.Setup(r => r.MarkDoneAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db"));

        await Should.ThrowAsync<TimeoutException>(() => Delivery().TryDeliverAsync(_user, Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public async Task TryDeliver_LogsCarryOnlyIdsKindsAndCounts_NoEmailOrToken()
    {
        RowHasAttempts(0);
        _client.Setup(c => c.EraseAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(MainErasureResult.Failed(DeliveryFailureKind.Refused));
        _rows.Setup(r => r.RecordFailureAsync(_user, It.IsAny<DeliveryFailureKind>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Delivery().TryDeliverAsync(_user, Ct);

        var text = string.Join(' ', _audit.Logs.GetSnapshot().Select(record => record.Message));
        text.ShouldNotContain("@");
        text.ShouldNotContain("Bearer");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public async Task TryDeliver_MainFails_DoesNotCompleteAndDoesNotWakeTheConfirmationDispatcher()
    {
        RowHasAttempts(0);
        _client.Setup(c => c.EraseAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(MainErasureResult.Failed(DeliveryFailureKind.Timeout));
        _rows.Setup(r => r.RecordFailureAsync(_user, DeliveryFailureKind.Timeout, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        (await Delivery().TryDeliverAsync(_user, Ct)).ShouldBeFalse();

        _rows.Verify(r => r.MarkDoneAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public async Task TryDeliver_TheCompletionTransactionFails_DoesNotWakeTheConfirmationDispatcher()
    {
        RowHasAttempts(0);
        _client.Setup(c => c.EraseAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(MainErasureResult.Ok(1, 0));
        _rows.Setup(r => r.MarkDoneAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database error"));

        await Should.ThrowAsync<InvalidOperationException>(() => Delivery().TryDeliverAsync(_user, Ct));

        _signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public async Task TryDeliver_NothingPending_CallsNeitherMainNorTheSignal()
    {
        _rows.Setup(r => r.GetPendingAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync((PendingErasure?)null);

        (await Delivery().TryDeliverAsync(_user, Ct)).ShouldBeTrue();

        _client.VerifyNoOtherCalls();
        _signal.Verify(s => s.Notify(), Times.Never);
    }
}
