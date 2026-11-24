using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>The shape of the pending-row queries (translated to SQL text only, never executed). The statements themselves are manual checks.</summary>
public sealed class EfPendingErasureStoreTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly DeletionConfirmationOptions _options = new();
    private readonly DeletionConfirmationBacklog _backlog = new();

    public void Dispose() => _db.Dispose();

    private EfPendingErasureStore NewStore() => new(_db, _transactions.Object, Options.Create(_options), _backlog);

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Pending_FiltersOnMainErasedAtIsNull_LikeTheFilteredIndex()
    {
        var sql = NewStore().Pending().ToQueryString();

        sql.ShouldContain("[auth].[UserErasures]");
        sql.ShouldContain("[u].[MainErasedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void DueQuery_TakesAtMostTheLimit_OldestRequestFirst_AndOnlyDueRows()
    {
        var sql = NewStore().DueQuery(new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero), 100).ToQueryString();

        sql.ShouldContain("TOP(@");
        sql.ShouldContain("[MainErasedAt] IS NULL");
        sql.ShouldContain("[NextAttemptAt] <= @");
        sql.ShouldContain("ORDER BY [u].[RequestedAt]");
        sql.ShouldNotContain("Email", Case.Insensitive);
    }

    private static readonly DateTimeOffset _now = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public async Task MarkDone_RunsInsideTheTransactionRunner_NotBesideIt()
    {
        Func<CancellationToken, Task<bool>>? operation = null;
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Callback((Func<CancellationToken, Task<bool>> op, CancellationToken _) => operation = op)
            .Returns(Task.CompletedTask);

        await NewStore().MarkDoneAsync(Guid.NewGuid(), _now, TestContext.Current.CancellationToken);

        operation.ShouldNotBeNull("the statements are inside the transaction runner, not run beside it");
        _transactions.Verify(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()), Times.Once);
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public void Completion_TargetsOnlyTheWaitingRowOfThisUser_WithABoundParameter()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var sql = DeletionConfirmationCompletion.Waiting(_db, id).ToQueryString();

        sql.ShouldContain("[auth].[DeletionConfirmations]");
        sql.ShouldContain("[ErasureCompletedAt] IS NULL");
        sql.ShouldContain("[UserId] = @");
        sql.Split("WHERE")[1].ShouldNotContain("11111111-2222-3333-4444-555555555555");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public void DeleteByAfterCompletion_KeepsTheEarlierStop_AndCapsALaterOneAtTheSendWindow()
    {
        var completed = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        var limit = completed + TimeSpan.FromHours(24);
        var rule = DeletionConfirmationCompletion.DeleteByAfterCompletion(limit).Compile();

        // The 30-day stop is far later than completion + 24 h: it is cut to the limit.
        rule(new DeletionConfirmation { DeleteBy = completed.AddDays(29) }).ShouldBe(limit);

        // Exactly at the boundary, and earlier than the boundary: unchanged (never extended).
        rule(new DeletionConfirmation { DeleteBy = limit }).ShouldBe(limit);
        rule(new DeletionConfirmation { DeleteBy = limit.AddSeconds(-1) }).ShouldBe(limit.AddSeconds(-1));
        rule(new DeletionConfirmation { DeleteBy = completed.AddHours(-5) }).ShouldBe(completed.AddHours(-5));

        // One tick over the boundary is cut: the database check constraint would otherwise reject the row.
        rule(new DeletionConfirmation { DeleteBy = limit.AddTicks(1) }).ShouldBe(limit);
    }
}
