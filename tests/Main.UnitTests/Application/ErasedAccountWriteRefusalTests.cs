using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Listings.Edit;
using Main.Application.Results;
using Main.Domain.Authors;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>
/// A still-valid access token of an erased account (FEAT-010) must not write anything: create, edit and report answer 401
/// <c>account-deleted</c> when the author upsert meets the tombstone, undo what they uploaded and log no personal data.
/// </summary>
public sealed class ErasedAccountWriteRefusalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Create_ByAnErasedAccount_Is401AccountDeleted_NothingIsSaved_AndTheUploadedPhotosGo()
    {
        using var fixture = new CreateListingFixture();
        fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithDeletes().WithTransaction();
        fixture.Authors.Setup(a => a.UpsertAsync(ListingBuilder.AuthorId, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AccountErasedException());

        var result = await fixture.Handler().HandleAsync(CreateListingFixture.Command(photos: 1, email: "stale.token@example.com"), Ct);

        result.Status.ShouldBe(ResultStatus.Unauthorized);
        result.Code.ShouldBe("account-deleted");
        fixture.Commits.ShouldBe(0);
        fixture.Added.ShouldBeEmpty();
        fixture.OutboxRows.ShouldBeEmpty();
        fixture.UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, CreateListingFixture.PhotoId(1), It.IsAny<CancellationToken>()), Times.Once);
        var log = fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8704);
        log.Message.ShouldContain(ListingBuilder.AuthorId.ToString());
        log.Message.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Edit_ByAnErasedAccount_Is401AccountDeleted_NothingIsSaved_AndTheNewPhotosGo()
    {
        using var fixture = new ManageListingFixture();
        var stored = ManageListingFixture.StoredListing(photos: 2);
        fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(Guid.Parse("eeeeeeee-0000-0000-0000-000000000001"));
        fixture.Authors.Setup(a => a.UpsertAsync(ListingBuilder.AuthorId, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AccountErasedException());

        OperationResult<ListingDetailsView> result = await fixture.EditHandler().HandleAsync(ManageListingFixture.Edit(newPhotos: 1), Ct);

        result.Status.ShouldBe(ResultStatus.Unauthorized);
        result.Code.ShouldBe("account-deleted");
        fixture.Commits.ShouldBe(0);
        fixture.Journal.ShouldNotContain("save");
        fixture.EditLogger.Collector.GetSnapshot().Single(record => record.Id.Id == 8704).Message.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Report_ByAnErasedAccount_Is401AccountDeleted_AndNothingIsAdded()
    {
        var reporter = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");
        var listings = new Mock<IListingQueries>(MockBehavior.Strict);
        var reports = new Mock<IReportRepository>(MockBehavior.Strict);
        var authors = new Mock<IAuthorDirectory>(MockBehavior.Strict);
        var unitOfWork = new Mock<IUnitOfWork>(MockBehavior.Strict);
        var logger = new Microsoft.Extensions.Logging.Testing.FakeLogger<Main.Application.Reports.ReportListingHandler>();
        using var meters = new TestMeterFactory();
        listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public());
        reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        reports.Setup(r => r.ExistsAsync(ListingBuilder.ListingId, reporter, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        reports.Setup(r => r.GetActivityAsync(reporter, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ReporterActivity(0, null));
        unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(reporter, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>((operation, token) => operation(token));
        authors.Setup(a => a.UpsertAsync(reporter, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AccountErasedException());
        var ids = new Mock<ISequentialIdGenerator>();
        ids.Setup(i => i.NewId()).Returns(Guid.NewGuid());
        var handler = new Main.Application.Reports.ReportListingHandler(
            new Main.Application.Reports.ReportListingValidator(),
            listings.Object,
            reports.Object,
            authors.Object,
            unitOfWork.Object,
            ids.Object,
            new Microsoft.Extensions.Time.Testing.FakeTimeProvider(ListingBuilder.Now),
            Microsoft.Extensions.Options.Options.Create(new Main.Application.Listings.ListingsOptions()),
            new Main.Application.Observability.MainMetrics(meters),
            logger);

        var result = await handler.HandleAsync(
            new Main.Application.Reports.ReportListingCommand(reporter, "stale@example.com", ListingBuilder.ListingId, Main.Domain.Moderation.ReportReason.SpamOrScam, "a comment"),
            Ct);

        result.Status.ShouldBe(ResultStatus.Unauthorized);
        result.Code.ShouldBe("account-deleted");
        reports.Verify(r => r.Add(It.IsAny<Main.Domain.Moderation.ListingReport>()), Times.Never);
        unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        var log = logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8704);
        log.Message.ShouldContain(reporter.ToString());
        log.Message.ShouldNotContain("@");
        log.Message.ShouldNotContain("comment");
    }
}
