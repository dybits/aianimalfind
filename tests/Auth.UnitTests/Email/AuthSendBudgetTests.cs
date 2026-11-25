using System.Reflection;
using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Email;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Persistence.Configurations;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Email;

/// <summary>The persisted send budget (FEAT-018, SEC-013-04): the restore gate, its retry gap, the reserve flag and the send-log table.</summary>
public sealed class AuthSendBudgetTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeEmailSendLog _log = new();
    private readonly Mock<IDeletionConfirmationStore> _store = new(MockBehavior.Strict);
    private readonly DeletionConfirmationBacklog _backlog = new();
    private readonly EmailSendThrottle _throttle = new(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 1, MaxPerHour = 2 }));
    private readonly ServiceProvider _provider;
    private int _summaryReads;

    public AuthSendBudgetTests()
    {
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _summaryReads++)
            .ReturnsAsync(Summary(due: 0));
        _provider = new ServiceCollection()
            .AddSingleton<IEmailSendLog>(_log)
            .AddSingleton(_store.Object)
            .BuildServiceProvider();
    }

    public void Dispose() => _provider.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private static ConfirmationSummary Summary(int due) => new(due, 0, null, null, null);

    private AuthSendBudget Budget() =>
        new(_provider.GetRequiredService<IServiceScopeFactory>(), _throttle, _backlog, _time, NullLogger<AuthSendBudget>.Instance);

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public async Task Restore_SeedsTheThrottleFromRowsInTheLastHour_AndIgnoresOlderOnes()
    {
        _log.Recorded.AddRange([Now.AddMinutes(-90), Now.AddMinutes(-10)]);

        (await Budget().EnsureRestoredAsync(Ct)).ShouldBeTrue();

        _throttle.Allowance(Now).ShouldBe(1, "one send of the last hour counts, the 90 minute old one does not");
        _throttle.NextAvailableAt(Now).ShouldBe(Now, "a single recent send leaves one hourly send and the minute is free");
        _throttle.TryAcquire(Now).ShouldBeTrue();
        _throttle.TryAcquire(Now.AddMinutes(2)).ShouldBeFalse("the hourly budget of 2 is now used up");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public async Task Restore_WithTwoRecentSends_BlocksUntilTheOldestIsAnHourOld()
    {
        var oldest = Now.AddMinutes(-10);
        _log.Recorded.AddRange([oldest, Now.AddMinutes(-5)]);

        await Budget().EnsureRestoredAsync(Ct);

        _throttle.Allowance(Now).ShouldBe(0);
        _throttle.NextAvailableAt(Now).ShouldBe(oldest.AddHours(1));
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(0, false, false)]
    [InlineData(0, true, true)]
    [Trait("AC", "FEAT-018/US-6/S1")]
    public async Task Restore_SetsTheReserveFlagOnlyWhenDue_NeverClearsIt(int due, bool before, bool expected)
    {
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Summary(due));
        _backlog.SetWaitingForBudget(before);

        await Budget().EnsureRestoredAsync(Ct);

        _backlog.WaitingForBudget.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S5")]
    public async Task Restore_StoreFailure_ReturnsFalse_NeverThrows_AndNothingIsSeeded()
    {
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("server=secret.example;password=hunter2"));
        _log.Recorded.Add(Now.AddMinutes(-5));

        (await Budget().EnsureRestoredAsync(Ct)).ShouldBeFalse();

        _throttle.Allowance(Now).ShouldBe(1, "nothing was seeded: a failed restore leaves the gate closed, not half open");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S5")]
    public async Task Restore_Failure_IsNotRetriedWithin30Seconds_ButIsAfterwards()
    {
        var failing = true;
        var reads = 0;
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                reads++;
                return failing ? Task.FromException<ConfirmationSummary>(new InvalidOperationException()) : Task.FromResult(Summary(0));
            });
        var budget = Budget();

        (await budget.EnsureRestoredAsync(Ct)).ShouldBeFalse();
        failing = false;
        _time.Advance(TimeSpan.FromSeconds(29));
        (await budget.EnsureRestoredAsync(Ct)).ShouldBeFalse("still inside the 30 second gap");
        reads.ShouldBe(1, "the gap blocks a second read");

        _time.Advance(TimeSpan.FromSeconds(2));
        (await budget.EnsureRestoredAsync(Ct)).ShouldBeTrue();
        (await budget.EnsureRestoredAsync(Ct)).ShouldBeTrue();
        reads.ShouldBe(2, "restored once; later calls read nothing");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S5")]
    public async Task Restore_Failure_LogsOnlyTheExceptionType_NoValues()
    {
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("password=hunter2"));
        var logger = new CapturingLogger<AuthSendBudget>();
        var budget = new AuthSendBudget(_provider.GetRequiredService<IServiceScopeFactory>(), _throttle, _backlog, _time, logger);

        await budget.EnsureRestoredAsync(Ct);

        logger.Messages.ShouldHaveSingleItem().ShouldBe("The e-mail send budget could not be restored from the database; no mail is sent until it is. ExceptionType=InvalidOperationException");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S5")]
    public async Task Restore_ConcurrentCallers_ReadTheStoreOnce()
    {
        var budget = Budget();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => budget.EnsureRestoredAsync(Ct), Ct)));

        results.ShouldAllBe(restored => restored);
        _summaryReads.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S5")]
    public void Construction_DoesNotTouchTheStore_SoHostStartDoesNotWakeTheDatabase()
    {
        _ = Budget();

        _summaryReads.ShouldBe(0);
        _log.Recorded.ShouldBeEmpty();
        _store.Verify(s => s.GetSummaryAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S4")]
    public async Task Restore_Cancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Budget().EnsureRestoredAsync(cts.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public void Entry_HoldsOnlyAnIdAndATimestamp_NoUserNoAddress()
    {
        typeof(EmailSendLogEntry).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
            .ShouldBe(["Id", "SentAt"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public void Model_IsATableInTheAuthSchema_WithASequentialKeyAndASentAtIndex()
    {
        using var context = new AuthDbContext(
            new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(EmailSendLogEntry)).ShouldNotBeNull();

        entity.GetSchema().ShouldBe("auth");
        entity.GetTableName().ShouldBe("EmailSendLog");
        entity.FindProperty("Id").ShouldNotBeNull().ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
        entity.GetForeignKeys().ShouldBeEmpty();
        entity.GetIndexes().ShouldHaveSingleItem().GetDatabaseName().ShouldBe(EmailSendLogConfiguration.SentAtIndexName);
        entity.GetIndexes().Single().Properties.Select(p => p.Name).ShouldBe(["SentAt"]);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S3")]
    public void Migration_IsAdditive_AndDownDropsTheTable()
    {
        var migration = typeof(AuthDbContext).Assembly.GetTypes().Single(t => t.Name == "AddEmailSendLog");
        var instance = (Microsoft.EntityFrameworkCore.Migrations.Migration)Activator.CreateInstance(migration)!;

        instance.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateTableOperation>().ShouldHaveSingleItem().Name.ShouldBe("EmailSendLog");
        instance.UpOperations.Count.ShouldBe(2);
        instance.DownOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation>().ShouldHaveSingleItem().Name.ShouldBe("EmailSendLog");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-6/S6")]
    public void NoAuthEndpoint_CanTouchTheBudgetOrTheSendLog()
    {
        // The Auth.Api assembly (endpoints, handlers, hosting) has no constructor, field or method parameter of the budget types: no route can write them.
        var forbidden = new[] { typeof(IAuthSendBudget), typeof(IEmailSendLog), typeof(EmailSendThrottle) };
        var api = typeof(global::Auth.Api.Hosting.AuthPolicies).Assembly;

        var offenders = api.GetTypes()
            .Where(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).SelectMany(c => c.GetParameters()).Any(p => forbidden.Contains(p.ParameterType))
                || type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Any(f => forbidden.Contains(f.FieldType))
                || type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).SelectMany(m => m.GetParameters()).Any(p => forbidden.Contains(p.ParameterType)))
            .Select(type => type.FullName)
            .ToList();

        offenders.ShouldBeEmpty();
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
