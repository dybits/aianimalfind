using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Email;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Email;

/// <summary>
/// The two senders and the erasure completion against the persisted send budget (FEAT-018, SEC-013-04): the restore gate, record before send,
/// the retry of a transaction, the reserve after a completed erasure. Fakes for the send log, Moq for the rest; no database.
/// </summary>
public sealed class SendLogWiringTests : IDisposable
{
    private const string Address = "secret.person@example.test";
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid _a = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _b = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEmailVerificationStore> _verificationStore = new(MockBehavior.Strict);
    private readonly Mock<IDeletionConfirmationStore> _confirmationStore = new(MockBehavior.Strict);
    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly Mock<IEmailVerificationTokenGenerator> _tokens = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly DeletionConfirmationBacklog _backlog = new();
    private readonly FakeEmailSendLog _log = new();
    private readonly EmailSendThrottle _throttle = new(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 1, MaxPerHour = 2 }));
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly List<string> _journal = [];
    private int _attempts = 1;

    public SendLogWiringTests()
    {
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
            {
                for (var attempt = 1; attempt <= _attempts; attempt++)
                {
                    await operation(ct);
                }
            });
        _tokens.Setup(t => t.Generate()).Returns(Token);
        _verificationStore.Setup(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new VerificationAccount(Address, false));
        _verificationStore.Setup(s => s.IssueAsync(_user, It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("send"))
            .ReturnsAsync(EmailSendResult.Sent());
        _log.OnRecord = () => _journal.Add("record");
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>A real restore gate over the fake log and a confirmation store that reports <paramref name="due"/> due rows.</summary>
    private (AuthSendBudget Budget, ServiceProvider Provider) RealBudget(EmailSendThrottle throttle, int due = 0)
    {
        _confirmationStore.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ConfirmationSummary(due, 0, null, null, null));
        var provider = new ServiceCollection()
            .AddSingleton<IEmailSendLog>(_log)
            .AddSingleton(_confirmationStore.Object)
            .BuildServiceProvider();
        return (new AuthSendBudget(provider.GetRequiredService<IServiceScopeFactory>(), throttle, _backlog, _time, NullLogger<AuthSendBudget>.Instance), provider);
    }

    private EmailVerificationService Verification(IAuthSendBudget budget, EmailSendThrottle? throttle = null) => new(
        _verificationStore.Object,
        _transactions.Object,
        _tokens.Object,
        _sender.Object,
        throttle ?? _throttle,
        budget,
        _log,
        _backlog,
        Options.Create(new EmailVerificationOptions()),
        Options.Create(new EmailSenderOptions { WebBaseUrl = "https://app.example.test" }),
        _identity.UserManager,
        TestRemoval.Off(),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

    private DeletionConfirmationPass Pass(IAuthSendBudget budget, EmailSendThrottle? throttle = null) => new(
        _confirmationStore.Object,
        _sender.Object,
        throttle ?? _throttle,
        budget,
        _log,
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

    private void PassBasics(params DueConfirmation[] rows)
    {
        _confirmationStore.Setup(s => s.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _confirmationStore.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        _confirmationStore.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ConfirmationSummary(0, 0, null, null, null));
    }

    // ---- verification mail ----

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S4")]
    public async Task Verification_NotRestored_ReturnsBudgetExhausted_WritesNothing_SendsNothing()
    {
        var closed = new FakeSendBudget(restored: false);
        var strict = new Mock<IEmailVerificationStore>(MockBehavior.Strict);
        var service = new EmailVerificationService(
            strict.Object, _transactions.Object, _tokens.Object, _sender.Object, _throttle, closed, _log, _backlog,
            Options.Create(new EmailVerificationOptions()), Options.Create(new EmailSenderOptions { WebBaseUrl = "https://app.example.test" }),
            _identity.UserManager, TestRemoval.Off(), _time, _audit.Audit, _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

        var result = await service.IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        _log.Recorded.ShouldBeEmpty();
        _throttle.Allowance(Now).ShouldBe(1);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _transactions.Verify(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public async Task Verification_Sent_RecordsExactlyOneSendInTheTransaction_AtTheAcquireTime()
    {
        var result = await Verification(new FakeSendBudget()).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Sent);
        _log.Recorded.ShouldBe([Now]);
        _journal.ShouldBe(["record", "send"], "the durable copy is written in the issue transaction, before the mail leaves");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public async Task Verification_TransactionRetry_RecordsOnEveryAttempt_ButTakesTheBudgetOnce()
    {
        _attempts = 2;
        var throttle = new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 5, MaxPerHour = 3 }));

        await Verification(new FakeSendBudget(), throttle).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        _log.Recorded.Count.ShouldBe(2, "the first attempt was rolled back, so its row has to be written again");
        throttle.Allowance(Now).ShouldBe(2, "the in-memory budget was taken once");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S2")]
    public async Task Verification_AfterARestart_KeepsTheLastHourlySendBack()
    {
        // Two sends 10 minutes ago filled the hour before the "restart"; a new process starts with an empty throttle.
        _log.Recorded.AddRange([Now.AddMinutes(-11), Now.AddMinutes(-10)]);
        var fresh = new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 1, MaxPerHour = 2 }));
        var (budget, provider) = RealBudget(fresh);
        using var _ = provider;

        var result = await Verification(budget, fresh).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S2")]
    public async Task Verification_AfterARestart_SendsAgainOnceTheSendsAreAnHourOld()
    {
        _log.Recorded.AddRange([Now.AddMinutes(-62), Now.AddMinutes(-61)]);
        var fresh = new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 1, MaxPerHour = 2 }));
        var (budget, provider) = RealBudget(fresh);
        using var _ = provider;

        var result = await Verification(budget, fresh).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Sent);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S1")]
    public async Task Verification_AfterARestart_WithADueDeletionMail_ReservesTheLastSendForIt()
    {
        _log.Recorded.Add(Now.AddMinutes(-10));
        var fresh = new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 1, MaxPerHour = 2 }));
        var (budget, provider) = RealBudget(fresh, due: 1);
        using var _ = provider;

        var result = await Verification(budget, fresh).IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        _backlog.WaitingForBudget.ShouldBeTrue("restored from the store, not lost with the process");
        result.Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted, "one hourly send is left and it belongs to the deletion mail");
    }

    // ---- deletion confirmation pass ----

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S4")]
    public async Task Pass_RecordsTheSendBeforeSendingIt()
    {
        PassBasics(Row(_a));
        var row = Row(_a);
        _confirmationStore.Setup(s => s.CompleteAsync(_a, row.LeaseUntil, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Pass(new FakeSendBudget()).RunPassAsync(Ct);

        _journal.ShouldBe(["record", "send"]);
        _log.Recorded.ShouldBe([Now]);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S4")]
    public async Task Pass_RecordFailure_SendsNothing_AndPostponesTheRowForOneMinute_WithoutLoggingTheMessage()
    {
        var row = Row(_a);
        PassBasics(row);
        _log.FailWith = new InvalidOperationException("Server=secret;Password=hunter2");
        var postponed = new List<DateTimeOffset>();
        _confirmationStore.Setup(s => s.PostponeAsync(_a, row.LeaseUntil, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, DateTimeOffset _, DateTimeOffset until, CancellationToken _) => postponed.Add(until))
            .ReturnsAsync(true);

        await Pass(new FakeSendBudget()).RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        postponed.ShouldBe([Now + TimeSpan.FromMinutes(1)]);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S5")]
    public async Task Pass_StoreUnreadable_PostponesTheRowOneMinute_AndSendsNothing()
    {
        var row = Row(_a);
        var second = Row(_b);
        PassBasics(row, second);
        var postponed = new List<(Guid User, DateTimeOffset Until)>();
        _confirmationStore.Setup(s => s.PostponeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((Guid user, DateTimeOffset _, DateTimeOffset until, CancellationToken _) => postponed.Add((user, until)))
            .ReturnsAsync(true);
        var closed = new FakeSendBudget(restored: false);

        var next = await Pass(closed).RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _log.Recorded.ShouldBeEmpty();
        postponed.ShouldBe([(_a, Now + TimeSpan.FromMinutes(1)), (_b, Now + TimeSpan.FromMinutes(1))], "the first postponement is a pause: the rest of the batch is given back for the same time");
        next.ShouldBeNull("nothing is due in the summary of this fake store");
    }

    // ---- erasure completion ----

    private EfPendingErasureStore Erasures(Func<Guid, DateTimeOffset, CancellationToken, Task<int>> completion)
    {
        var db = new AuthDbContext(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);
        return new EfPendingErasureStore(db, _transactions.Object, Options.Create(new DeletionConfirmationOptions()), _backlog)
        {
            CompletionOverride = completion,
        };
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [Trait("AC", "FEAT-018/US-6/S1")]
    public async Task ErasureCompletion_SetsTheReserve_OnlyWhenTheConditionalUpdateChangedARow(int rows, bool expected)
    {
        var store = Erasures((_, _, _) => Task.FromResult(rows));

        await store.MarkDoneAsync(_user, Now, Ct);

        _backlog.WaitingForBudget.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S1")]
    public async Task ErasureCompletion_DoesNotSetTheReserve_WhenTheTransactionFails()
    {
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
            {
                await operation(ct);
                throw new DbUpdateException("the commit failed");
            });
        var store = Erasures((_, _, _) => Task.FromResult(1));

        await Should.ThrowAsync<DbUpdateException>(() => store.MarkDoneAsync(_user, Now, Ct));

        _backlog.WaitingForBudget.ShouldBeFalse("the flag is set after the commit, never before");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S1")]
    public async Task ErasureCompletion_RetriedAttempt_StillSetsTheReserveOnceCommitted()
    {
        _attempts = 2;
        var calls = 0;
        var store = Erasures((_, _, _) => Task.FromResult(calls++ == 0 ? 0 : 1));

        await store.MarkDoneAsync(_user, Now, Ct);

        _backlog.WaitingForBudget.ShouldBeTrue("the result of the attempt that committed counts");
    }
}
