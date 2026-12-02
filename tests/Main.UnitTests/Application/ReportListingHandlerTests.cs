using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Reports;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>Reporting a listing (D4; US-6/S1 to S4): each branch with strict mocks, so every call a handler makes is stated.</summary>
public sealed class ReportListingHandlerTests : IDisposable
{
    private static readonly Guid _reporter = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");
    private static readonly Guid _reportId = Guid.Parse("cccccccc-0000-0000-0000-00000000000c");

    private readonly Mock<IListingQueries> _listings = new(MockBehavior.Strict);
    private readonly Mock<IReportRepository> _reports = new(MockBehavior.Strict);
    private readonly Mock<IAuthorDirectory> _authors = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<ISequentialIdGenerator> _ids = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ReportListingHandler> _logger = new();
    private readonly List<string> _journal = [];
    private readonly List<ListingReport> _added = [];
    private int _commits;

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReportListingHandler Handler(int perHour = 10) => new(
        new ReportListingValidator(),
        _listings.Object,
        _reports.Object,
        _authors.Object,
        _unitOfWork.Object,
        _ids.Object,
        _time,
        Options.Create(new ListingsOptions { ReportsPerHour = perHour }),
        new Main.Application.Observability.MainMetrics(_meters),
        _logger);

    private static ReportListingCommand Command(Guid? user = null, ReportReason reason = ReportReason.OffensiveContent, string? comment = "The photo is offensive") =>
        new(user ?? _reporter, "reporter@example.com", ListingBuilder.ListingId, reason, comment);

    private void SetupListing(PublicListingRow? row) =>
        _listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(row);

    private void SetupChecks(bool alreadyReported = false, int recent = 0, DateTimeOffset? oldest = null)
    {
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _reports.Setup(r => r.ExistsAsync(ListingBuilder.ListingId, _reporter, It.IsAny<CancellationToken>())).ReturnsAsync(alreadyReported);
        _reports.Setup(r => r.GetActivityAsync(_reporter, ListingBuilder.Now.AddHours(-1), It.IsAny<CancellationToken>())).ReturnsAsync(new ReporterActivity(recent, oldest));
    }

    private void SetupTransaction(Exception? saveFailure = null, bool lockGranted = true)
    {
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_reporter, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("lock");
                return Task.FromResult(lockGranted);
            });
        _ids.Setup(i => i.NewId()).Returns(_reportId);
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                if (await operation(token))
                {
                    _commits++;
                }
            });
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("save");
                return saveFailure is null ? Task.CompletedTask : Task.FromException(saveFailure);
            });
        _authors.Setup(a => a.UpsertAsync(_reporter, "reporter@example.com", ListingBuilder.Now, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("author");
                return Task.CompletedTask;
            });
        _reports.Setup(r => r.Add(It.IsAny<ListingReport>())).Callback<ListingReport>(report =>
        {
            _journal.Add("add");
            _added.Add(report);
        });
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_AnActiveListingOfSomeoneElse_IsStoredOpenWithTheReasonAndComment()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction();

        var result = await Handler().HandleAsync(Command(reason: ReportReason.SpamOrScam), Ct);

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ShouldBeTrue();
        var report = _added.ShouldHaveSingleItem();
        report.Id.ShouldBe(_reportId);
        report.ListingId.ShouldBe(ListingBuilder.ListingId);
        report.ReporterId.ShouldBe(_reporter);
        report.Reason.ShouldBe(ReportReason.SpamOrScam);
        report.Comment.ShouldBe("The photo is offensive");
        report.IsOpen.ShouldBeTrue();
        _journal.ShouldBe(["lock", "author", "add", "save"], "the per-user lock comes first, then the author row is written with the report");
        _commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_WithoutAComment_IsAccepted()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction();

        (await Handler().HandleAsync(Command(comment: null), Ct)).Status.ShouldBe(ResultStatus.Created);

        _added.Single().Comment.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_LogsIdsAndTheReasonCodeOnly_NeverTheCommentOrTheEmail()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction();

        await Handler().HandleAsync(Command(comment: "private comment text"), Ct);

        var log = _logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8601);
        log.Message.ShouldContain(_reporter.ToString());
        log.Message.ShouldContain("OffensiveContent");
        log.Message.ShouldNotContain("private comment");
        log.Message.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S2")]
    public async Task Report_AgainByTheSameUser_Is409AlreadyReportedAndNothingIsWritten()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks(alreadyReported: true);
        SetupTransaction();

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.AlreadyReported);
        _journal.ShouldBe(["lock"]);
        _commits.ShouldBe(0);
        _reports.Verify(r => r.Add(It.IsAny<ListingReport>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S2")]
    public async Task Report_WhenTheUniqueIndexRefusesTheRow_Is409AlreadyReported()
    {
        SetupListing(RowBuilder.Public());
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _reports.SetupSequence(r => r.ExistsAsync(ListingBuilder.ListingId, _reporter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        _reports.Setup(r => r.GetActivityAsync(_reporter, ListingBuilder.Now.AddHours(-1), It.IsAny<CancellationToken>())).ReturnsAsync(new ReporterActivity(0, null));
        SetupTransaction(saveFailure: new UniqueConstraintViolationException());

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.AlreadyReported);
        _commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S2")]
    public async Task Report_WhenAUniqueIndexRefusesButNoReportExists_IsATryAgainNotAnAlreadyReported()
    {
        // For example an Authors primary-key clash on a first write: the wrong message must not be shown.
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction(saveFailure: new UniqueConstraintViolationException());

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public async Task Report_WhenTheUserLockIsNotGranted_IsATryAgainAndNothingIsRead()
    {
        SetupListing(RowBuilder.Public());
        SetupTransaction(lockGranted: false);

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
        _journal.ShouldBe(["lock"]);
        _reports.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public async Task Report_OwnListing_Is403OwnListingAndNothingIsStored()
    {
        SetupListing(RowBuilder.Public(authorId: _reporter));

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        result.Code.ShouldBe(ResultCodes.OwnListing);
        _reports.VerifyNoOtherCalls();
        _unitOfWork.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S1")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public async Task Report_AListingThatIsNotActive_IsThe404OfAnUnknownOne(ListingStatus status)
    {
        SetupListing(RowBuilder.Public(status));

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _reports.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_UnknownOrDeletedListing_Is404()
    {
        SetupListing(null);
        (await Handler().HandleAsync(Command(), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        SetupListing(RowBuilder.Public(isDeleted: true));
        (await Handler().HandleAsync(Command(), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        _unitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public async Task Report_OwnClosedListing_IsThe404NotThe403BecauseOnlyActiveListingsCanBeReported()
    {
        SetupListing(RowBuilder.Public(ListingStatus.Closed, authorId: _reporter));

        (await Handler().HandleAsync(Command(), Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public async Task Report_TheTenthInAnHourIsAccepted()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks(recent: 9, oldest: ListingBuilder.Now.AddMinutes(-50));
        SetupTransaction();

        (await Handler().HandleAsync(Command(), Ct)).Status.ShouldBe(ResultStatus.Created);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public async Task Report_TheEleventhInAnHour_Is429ReportLimitWithRetryAfterWhenTheOldestLeavesTheWindow()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks(recent: 10, oldest: ListingBuilder.Now.AddMinutes(-40));
        SetupTransaction();

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.TooManyRequests);
        result.Code.ShouldBe(ResultCodes.ReportLimit);
        result.RetryAfter.ShouldBe(TimeSpan.FromMinutes(20));
        _journal.ShouldBe(["lock"], "the cap is counted under the user lock, and nothing is written");
        _commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public async Task Report_TheLimitIsConfigurable()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks(recent: 3, oldest: ListingBuilder.Now.AddMinutes(-5));
        SetupTransaction();

        (await Handler(perHour: 3).HandleAsync(Command(), Ct)).Status.ShouldBe(ResultStatus.TooManyRequests);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_InvalidReasonOrLongComment_Is400AndNothingIsRead()
    {
        var badReason = await Handler().HandleAsync(Command(reason: (ReportReason)99), Ct);
        badReason.Status.ShouldBe(ResultStatus.Invalid);
        badReason.Errors["reason"].ShouldBe([DomainErrorCodes.ReasonInvalid]);

        var longComment = await Handler().HandleAsync(Command(comment: new string('c', 501)), Ct);
        longComment.Status.ShouldBe(ResultStatus.Invalid);
        longComment.Errors["comment"].ShouldBe([DomainErrorCodes.CommentTooLong]);

        _listings.VerifyNoOtherCalls();
        _unitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_CommentOf500CharactersIsAccepted_AndTheLengthIsCountedAfterTrimming()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction();

        (await Handler().HandleAsync(Command(comment: "  " + new string('c', 500) + "  "), Ct)).Status.ShouldBe(ResultStatus.Created);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_WhenTheDatabaseFails_Is503AndTheLogHasTheExceptionTypeOnly()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction(saveFailure: new InvalidOperationException("Server=tcp:hidden"));

        var result = await Handler().HandleAsync(Command(comment: "private comment"), Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        var log = _logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8602);
        log.Message.ShouldContain(nameof(InvalidOperationException));
        log.Message.ShouldNotContain("hidden");
        log.Message.ShouldNotContain("private comment");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_RetriedAfterALostCommitAnswer_IsSuccessWithoutASecondReport()
    {
        SetupListing(RowBuilder.Public());
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _reports.SetupSequence(r => r.ExistsAsync(ListingBuilder.ListingId, _reporter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        _reports.Setup(r => r.GetActivityAsync(_reporter, ListingBuilder.Now.AddHours(-1), It.IsAny<CancellationToken>())).ReturnsAsync(new ReporterActivity(0, null));
        SetupTransaction();
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                await operation(token);
                await operation(token);
            });

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Created);
        _added.Count.ShouldBe(1);
        _journal.Count(entry => entry == "save").ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Command_ToString_RedactsTheEmailAndTheComment()
    {
        Command().ToString().ShouldBe("[redacted]");
    }

    [Fact]
    public void ReportsPerHour_DefaultsToTenAndIsValidated()
    {
        new ListingsOptions().ReportsPerHour.ShouldBe(10);
        new ListingsOptionsValidator().Validate(null, new ListingsOptions { ReportsPerHour = 0 }).Failed.ShouldBeTrue();
        new ListingsOptionsValidator().Validate(null, new ListingsOptions { ReportsPerHour = 1001 }).Failed.ShouldBeTrue();
        new ListingsOptionsValidator().Validate(null, new ListingsOptions { ReportsPerHour = 10 }).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public async Task Report_ListingDeletedBetweenTheFirstLookAndTheInsert_Is404_NothingIsWritten()
    {
        SetupListing(RowBuilder.Public());
        SetupTransaction();
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _added.ShouldBeEmpty();
        _journal.ShouldBe(["lock"]);
        _commits.ShouldBe(0);
        _reports.Verify(r => r.Add(It.IsAny<ListingReport>()), Times.Never);
        _authors.Verify(a => a.UpsertAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public async Task Report_TheListingRowIsLockedBeforeAnythingIsWritten()
    {
        SetupListing(RowBuilder.Public());
        SetupChecks();
        SetupTransaction();
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("listing-lock"))
            .ReturnsAsync(true);

        var result = await Handler().HandleAsync(Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Created);
        _journal.ShouldBe(["lock", "listing-lock", "author", "add", "save"]);
    }
}
