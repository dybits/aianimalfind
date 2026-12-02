using System.Security.Claims;
using System.Text.Json;
using Main.Api.Features.Moderation;
using Main.Api.Features.Reports;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Moderation;
using Main.Application.Reports;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The report and moderation endpoints called as methods (D4, D5, D6): token to command, result to status, problem and wire shape.</summary>
public sealed class ReportAndModerationEndpointsTests : IDisposable
{
    private static readonly Guid _reporter = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

    private readonly ModerationFixture _moderation = new();
    private readonly Mock<IListingQueries> _listings = new(MockBehavior.Strict);
    private readonly Mock<IReportRepository> _reports = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();

    public void Dispose()
    {
        _moderation.Dispose();
        _meters.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Reporter(string? email = "reporter@example.com") => MultipartRequest.Principal(_reporter, email);

    private static ClaimsPrincipal Moderator(string? email = ModerationFixture.ModeratorEmail) => MultipartRequest.Principal(ModerationFixture.Moderator, email);

    private ReportListingHandler ReportHandler() => new(
        new ReportListingValidator(),
        _listings.Object,
        _reports.Object,
        Mock.Of<IAuthorDirectory>(MockBehavior.Strict),
        _unitOfWork.Object,
        Mock.Of<ISequentialIdGenerator>(),
        new FakeTimeProvider(ListingBuilder.Now),
        Options.Create(new ListingsOptions()),
        new Main.Application.Observability.MainMetrics(_meters),
        new FakeLogger<ReportListingHandler>());

    private Task<IResult> Report(ClaimsPrincipal principal, string? reason = "OffensiveContent", string? comment = null) =>
        ReportListingEndpoint.HandleAsync(ListingBuilder.ListingId, new ReportListingRequest(reason, comment), principal, ReportHandler(), Ct);

    // ---- report ----

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S5")]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Report_WithoutAUsableToken_Is401AndNothingIsRead()
    {
        (await Report(new ClaimsPrincipal(new ClaimsIdentity()))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        (await Report(Reporter(email: null))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);

        _listings.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S1")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Scam")]
    [InlineData("7")]
    [InlineData("1")]
    [InlineData("OffensiveContent,Other")]
    public async Task Report_AnUnknownReason_Is400WithTheCodeAndNothingIsRead(string? reason)
    {
        var result = await Report(Reporter(), reason);

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors["reason"].ShouldBe(["reason.invalid"]);
        _listings.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S1")]
    [InlineData("OffensiveContent", ReportReason.OffensiveContent)]
    [InlineData("offensivecontent", ReportReason.OffensiveContent)]
    [InlineData("SpamOrScam", ReportReason.SpamOrScam)]
    [InlineData(" WrongOrFake ", ReportReason.WrongOrFake)]
    [InlineData("OTHER", ReportReason.Other)]
    public void ParseReason_AcceptsTheNamesOfTheEnumOnly(string text, ReportReason expected)
    {
        ReportListingEndpoint.ParseReason(text).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public async Task Report_OwnListing_Is403WithTheOwnListingType()
    {
        _listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public(authorId: _reporter));

        var problem = (await Report(Reporter())).ShouldBeOfType<ProblemHttpResult>();

        problem.StatusCode.ShouldBe(403);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/own-listing");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_UnknownOrNotActiveListing_Is404()
    {
        _listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public(ListingStatus.Closed));

        (await Report(Reporter())).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S2")]
    public async Task Report_AgainByTheSameUser_Is409AlreadyReported()
    {
        _listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public());
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _reports.Setup(r => r.ExistsAsync(ListingBuilder.ListingId, _reporter, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_reporter, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) => await operation(token));

        var problem = (await Report(Reporter())).ShouldBeOfType<ProblemHttpResult>();

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/already-reported");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public async Task Report_OverTheHourlyLimit_Is429ReportLimitWithRetryAfter()
    {
        _listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public());
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _reports.Setup(r => r.ExistsAsync(ListingBuilder.ListingId, _reporter, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _reports.Setup(r => r.GetActivityAsync(_reporter, ListingBuilder.Now.AddHours(-1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReporterActivity(10, ListingBuilder.Now.AddMinutes(-30)));
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_reporter, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) => await operation(token));

        var result = (await Report(Reporter())).ShouldBeOfType<ProblemWithRetryAfter>();

        result.Problem.StatusCode.ShouldBe(429);
        result.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/report-limit");
        result.RetryAfterSeconds.ShouldBe(30 * 60);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_Success_Is201AndReportedTrue()
    {
        _listings.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public());
        _reports.Setup(r => r.LockActiveListingAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _reports.Setup(r => r.ExistsAsync(ListingBuilder.ListingId, _reporter, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _reports.Setup(r => r.GetActivityAsync(_reporter, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ReporterActivity(0, null));
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_reporter, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var ids = new Mock<ISequentialIdGenerator>();
        ids.Setup(i => i.NewId()).Returns(Guid.NewGuid());
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) => await operation(token));
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _reports.Setup(r => r.Add(It.IsAny<ListingReport>()));
        var authors = new Mock<IAuthorDirectory>();
        var handler = new ReportListingHandler(
            new ReportListingValidator(), _listings.Object, _reports.Object, authors.Object, _unitOfWork.Object, ids.Object,
            new FakeTimeProvider(ListingBuilder.Now), Options.Create(new ListingsOptions()), new Main.Application.Observability.MainMetrics(_meters), new FakeLogger<ReportListingHandler>());

        var result = await ReportListingEndpoint.HandleAsync(ListingBuilder.ListingId, new ReportListingRequest("Other", "x"), Reporter(), handler, Ct);

        var json = result.ShouldBeOfType<JsonHttpResult<ReportedResponse>>();
        json.StatusCode.ShouldBe(201);
        json.Value.ShouldBe(new ReportedResponse(true));
        authors.Verify(a => a.UpsertAsync(_reporter, "reporter@example.com", ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- queue and staff view ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public async Task Queue_DefaultsToPageOneOfTwenty_AndMapsTheItemsWithTheirReasons()
    {
        var row = new ModerationQueueRow(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, ListingStatus.Active, 3, ListingBuilder.Now, [new ReasonCount(ReportReason.OffensiveContent, 3)]);
        _moderation.ModerationQueries.Setup(q => q.GetQueueAsync(1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new ModerationQueuePage([row], 1));

        var result = await ModerationEndpoints.QueueAsync(new GetModerationQueueHandler(new GetModerationQueueValidator(), _moderation.ModerationQueries.Object), Ct);

        var body = result.ShouldBeOfType<Ok<ModerationQueueResponse>>().Value.ShouldNotBeNull();
        (body.Page, body.PageSize, body.Total).ShouldBe((1, 20, 1));
        var item = body.Items.ShouldHaveSingleItem();
        item.OpenReportCount.ShouldBe(3);
        item.Reasons.ShouldHaveSingleItem().ShouldBe(new ReasonCountResponse(ReportReason.OffensiveContent, 3));
        item.Title.ShouldBe("Found cat - Antakalnis");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public async Task Queue_BadPaging_Is400WithTheCode()
    {
        var result = await ModerationEndpoints.QueueAsync(
            new GetModerationQueueHandler(new GetModerationQueueValidator(), _moderation.ModerationQueries.Object), Ct, page: 0, pageSize: 51);

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors.Keys.ShouldBe(["page", "pageSize"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task StaffListing_ReturnsTheStaffShapeTheReportsAndTheAuditWithEmails()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _moderation.WithStaffView(
            listing,
            [new StaffReportRow(Guid.NewGuid(), ReportReason.SpamOrScam, null, "reporter@example.com", ListingBuilder.Now, null, null)],
            [new AuditRow(ModerationActionKind.Removed, "Spam", ModerationFixture.ModeratorEmail, ListingBuilder.Now)]);

        var result = await ModerationEndpoints.StaffListingAsync(
            listing.Id, new GetStaffListingHandler(_moderation.ListingQueries.Object, _moderation.ModerationQueries.Object), Ct);

        var body = result.ShouldBeOfType<Ok<StaffListingResponse>>().Value.ShouldNotBeNull();
        body.Listing.Viewer.ShouldBe(new Main.Api.Features.Listings.ViewerResponse(IsAuthor: false, IsStaff: true));
        body.Listing.AuthorEmail.ShouldBe(ModerationFixture.AuthorEmail);
        body.Listing.ExactLocation.ShouldNotBeNull();
        body.Listing.ChipNumber.ShouldBe(listing.ChipNumber);
        body.Listing.Removal.ShouldNotBeNull().Reason.ShouldBe("Earlier removal");
        body.Listing.Version.ShouldBeNull("the row version is the author's alone");
        body.Reports.ShouldHaveSingleItem().ReporterEmail.ShouldBe("reporter@example.com");
        body.Audit.ShouldHaveSingleItem().ActorEmail.ShouldBe(ModerationFixture.ModeratorEmail);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public async Task Restore_CappedToClosed_ReturnsTheNoticeAndTheAuditOutcome()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        var audit = new AuditRow(ModerationActionKind.Restored, "Fine", ModerationFixture.ModeratorEmail, ListingBuilder.Now, ListingStatus.Closed, true);
        _moderation.WithStored(listing).WithStaffView(listing, null, [audit]);
        _moderation.ActiveCount = 20;

        var result = await ModerationEndpoints.RestoreAsync(listing.Id, new ModerationReasonRequest("Fine"), Moderator(), _moderation.Restore(), Ct);

        var body = result.ShouldBeOfType<Ok<StaffListingResponse>>().Value.ShouldNotBeNull();
        body.ActionNotice.ShouldBe("restored-as-closed-active-limit");
        var entry = body.Audit.ShouldHaveSingleItem();
        entry.ResultingStatus.ShouldBe(ListingStatus.Closed);
        entry.ActiveLimitApplied.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task StaffListing_UnknownListing_Is404()
    {
        _moderation.ListingQueries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);

        var result = await ModerationEndpoints.StaffListingAsync(
            ListingBuilder.ListingId, new GetStaffListingHandler(_moderation.ListingQueries.Object, _moderation.ModerationQueries.Object), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public void StaffResponses_Serialise_WithoutTheReporterOrResolutionWhenAbsent_AndRedactTheirToString()
    {
        var response = new StaffReportResponse(Guid.NewGuid(), ReportReason.Other, null, null, ListingBuilder.Now, null, null);

        var json = JsonSerializer.Serialize(response, JsonForTests.Options);

        json.ShouldNotContain("comment");
        json.ShouldNotContain("reporterEmail");
        json.ShouldNotContain("resolvedAt");
        json.ShouldNotContain("resolution");
        json.ShouldContain("\"reason\":\"Other\"");
        response.ToString().ShouldBe("[redacted]");
        new AuditEntryResponse(ModerationActionKind.Removed, "r", "mod@example.com", ListingBuilder.Now).ToString().ShouldBe("[redacted]");
    }

    // ---- remove, restore, dismiss ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_Success_Is200WithTheStaffViewAndTheRemoval()
    {
        var listing = ModerationFixture.StoredListing();
        _moderation.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);

        var result = await ModerationEndpoints.RemoveAsync(
            ListingBuilder.ListingId, new ModerationReasonRequest("Offensive content"), Moderator(), _moderation.Remove(), Ct);

        var body = result.ShouldBeOfType<Ok<StaffListingResponse>>().Value.ShouldNotBeNull();
        body.Listing.Status.ShouldBe(ListingStatus.Removed);
        body.Listing.Removal.ShouldNotBeNull().Reason.ShouldBe("Offensive content");
        _moderation.AuditEntries.ShouldHaveSingleItem().ActorEmail.ShouldBe(ModerationFixture.ModeratorEmail);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_TheAuditEntryUsesTheTokenSubjectAndEmailNeverARequestValue()
    {
        var listing = ModerationFixture.StoredListing();
        _moderation.WithStored(listing, []).WithStaffView(listing);

        await ModerationEndpoints.RemoveAsync(
            ListingBuilder.ListingId, new ModerationReasonRequest("Spam"), MultipartRequest.Principal(Guid.Parse("dddddddd-0000-0000-0000-00000000000d"), "other.mod@example.com"), _moderation.Remove(), Ct);

        var entry = _moderation.AuditEntries.ShouldHaveSingleItem();
        entry.ActorUserId.ShouldBe(Guid.Parse("dddddddd-0000-0000-0000-00000000000d"));
        entry.ActorEmail.ShouldBe("other.mod@example.com");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S4")]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Actions_WithoutAUsableToken_Are401AndNothingIsLoaded(int variant)
    {
        var principal = variant == 0 ? new ClaimsPrincipal(new ClaimsIdentity()) : Moderator(email: null);
        var request = new ModerationReasonRequest("Reason");

        (await ModerationEndpoints.RemoveAsync(ListingBuilder.ListingId, request, principal, _moderation.Remove(), Ct)).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        (await ModerationEndpoints.RestoreAsync(ListingBuilder.ListingId, request, principal, _moderation.Restore(), Ct)).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        (await ModerationEndpoints.DismissAsync(ListingBuilder.ListingId, request, principal, _moderation.Dismiss(), Ct)).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);

        _moderation.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public async Task Remove_WithoutAReason_Is400WithTheCodeAndNothingChanges()
    {
        var result = await ModerationEndpoints.RemoveAsync(ListingBuilder.ListingId, new ModerationReasonRequest(null), Moderator(), _moderation.Remove(), Ct);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["reason"].ShouldBe(["reason.required"]);
        _moderation.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_AlreadyRemoved_Is409WithTheStableType()
    {
        _moderation.WithStored(ModerationFixture.StoredListing(ListingStatus.Removed), []);

        var problem = (await ModerationEndpoints.RemoveAsync(ListingBuilder.ListingId, new ModerationReasonRequest("x"), Moderator(), _moderation.Remove(), Ct)).ShouldBeOfType<ProblemHttpResult>();

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-not-removable");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public async Task Restore_Success_Is200WithAnActiveListing()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _moderation.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);

        var result = await ModerationEndpoints.RestoreAsync(ListingBuilder.ListingId, new ModerationReasonRequest("Reviewed, content is fine"), Moderator(), _moderation.Restore(), Ct);

        result.ShouldBeOfType<Ok<StaffListingResponse>>().Value!.Listing.Status.ShouldBe(ListingStatus.Active);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public async Task Restore_NotRemoved_Is409()
    {
        _moderation.WithStored(ModerationFixture.StoredListing(), []);

        var problem = (await ModerationEndpoints.RestoreAsync(ListingBuilder.ListingId, new ModerationReasonRequest("x"), Moderator(), _moderation.Restore(), Ct)).ShouldBeOfType<ProblemHttpResult>();

        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-not-removed");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public async Task Dismiss_Success_Is200_NoOpenReports_Is409()
    {
        var listing = ModerationFixture.StoredListing();
        _moderation.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);
        (await ModerationEndpoints.DismissAsync(ListingBuilder.ListingId, new ModerationReasonRequest("fine"), Moderator(), _moderation.Dismiss(), Ct)).ShouldBeOfType<Ok<StaffListingResponse>>();

        _moderation.Reports.Setup(r => r.GetOpenAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var problem = (await ModerationEndpoints.DismissAsync(ListingBuilder.ListingId, new ModerationReasonRequest("fine"), Moderator(), _moderation.Dismiss(), Ct)).ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/no-open-reports");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Actions_OnAnUnknownListing_Are404()
    {
        _moderation.WithStored(null);

        (await ModerationEndpoints.RemoveAsync(ListingBuilder.ListingId, new ModerationReasonRequest("x"), Moderator(), _moderation.Remove(), Ct)).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public async Task RemovedListing_TheAuthorSeesTheStatusAndTheReason_ThroughTheDetailMapper()
    {
        var listing = ModerationFixture.StoredListing();
        listing.Remove("Offensive content", ListingBuilder.Now);

        var response = Main.Api.Features.Listings.ListingResponseMapper.ToResponse(Main.Application.Listings.Details.ListingViews.ForAuthor(listing));

        response.Status.ShouldBe(ListingStatus.Removed);
        response.Removal.ShouldNotBeNull().Reason.ShouldBe("Offensive content");
        response.AuthorEmail.ShouldBeNull();
        await Task.CompletedTask;
    }
}
