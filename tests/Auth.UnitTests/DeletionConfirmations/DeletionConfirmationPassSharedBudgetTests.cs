using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.DeletionConfirmations;

/// <summary>
/// The deletion pass shares the send budget with the verification mail (FEAT-013 T5, ADR-0025): one atomic <c>TryAcquire</c> per row before
/// sending, the rest postponed when the budget is gone, and the backlog flag that gives the deletion mail priority.
/// </summary>
public sealed class DeletionConfirmationPassSharedBudgetTests : IDisposable
{
    private static readonly Guid _a = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _b = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IDeletionConfirmationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly FakeSendBudget _sendBudget = new();
    private readonly FakeEmailSendLog _sendLog = new();
    private readonly DeletionConfirmationBacklog _backlog = new();
    private readonly EmailSendThrottle _throttle = new(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 1, MaxPerHour = 2 }));

    public void Dispose() => _audit.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private DeletionConfirmationPass Pass() => new(
        _store.Object,
        _sender.Object,
        _throttle,
        _sendBudget,
        _sendLog,
        Options.Create(new DeletionConfirmationOptions()),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<DeletionConfirmationPass>(),
        _backlog);

    private DueConfirmation Row(Guid user) => new()
    {
        UserId = user,
        Email = "someone@example.test",
        MessageId = Guid.Parse($"{user.ToString("N")[..8]}-1111-1111-1111-111111111111"),
        ErasureCompletedAt = Now - TimeSpan.FromMinutes(2),
        Attempts = 0,
        DeleteBy = Now + TimeSpan.FromHours(20),
        LeaseUntil = Now + TimeSpan.FromMinutes(15),
    };

    private void Basics(Action? onClaim, params DueConfirmation[] rows)
    {
        _store.Setup(s => s.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback(() => onClaim?.Invoke())
            .ReturnsAsync(rows);
    }

    private void SummaryIs(int due) =>
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ConfirmationSummary(due, 0, null, null, null));

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public async Task Pass_BudgetTakenAfterTheClaim_SendsNothing_AndPostponesTheRows()
    {
        var first = Row(_a);
        var second = Row(_b);
        Basics(() => _throttle.TryAcquire(Now).ShouldBeTrue("verification mail took the slot after the claim"), first, second);
        var postponed = new List<(Guid User, DateTimeOffset Until)>();
        _store.Setup(s => s.PostponeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((Guid user, DateTimeOffset _, DateTimeOffset until, CancellationToken _) => postponed.Add((user, until)))
            .ReturnsAsync(true);

        // Allowance was 1 at claim time in this pass; the claim callback then spends it, so the single claimed row cannot be sent.
        SummaryIs(due: 2);

        await Pass().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        postponed.Select(p => p.User).ShouldBe([_a, _b]);
        postponed.ShouldAllBe(p => p.Until == _throttle.NextAvailableAt(Now) && p.Until > Now);
        _backlog.WaitingForBudget.ShouldBeTrue("a due confirmation is still waiting");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public async Task Pass_Sent_UsesTheBudgetOnce_AndClearsTheBacklogWhenNothingIsDue()
    {
        _backlog.SetWaitingForBudget(true);
        var row = Row(_a);
        Basics(null, row);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSendResult.Sent());
        _store.Setup(s => s.CompleteAsync(_a, row.LeaseUntil, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 0);

        await Pass().RunPassAsync(Ct);

        _throttle.Allowance(Now).ShouldBe(0, "exactly one slot was recorded for the one send");
        _backlog.WaitingForBudget.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public async Task Pass_DueRowsRemain_SetsTheBacklogFlag()
    {
        Basics(null);
        SummaryIs(due: 1);

        await Pass().RunPassAsync(Ct);

        _backlog.WaitingForBudget.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public async Task Passes_RunningInParallel_NeverSendMoreThanTheBudget()
    {
        var sends = 0;
        _store.Setup(s => s.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => [Row(Guid.NewGuid()), Row(Guid.NewGuid()), Row(Guid.NewGuid())]);
        _store.Setup(s => s.CompleteAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.PostponeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => Interlocked.Increment(ref sends))
            .ReturnsAsync(EmailSendResult.Sent());
        SummaryIs(due: 5);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Pass().RunPassAsync(Ct), Ct)));

        sends.ShouldBe(1, "the budget is 1 per minute");
        _throttle.Allowance(Now).ShouldBe(0);
    }
}
