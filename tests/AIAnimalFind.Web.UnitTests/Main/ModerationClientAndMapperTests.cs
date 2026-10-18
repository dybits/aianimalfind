using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The PR 4 calls of the Main client (report and the moderation API) and the texts of their refusals (D8, D9).</summary>
public sealed class ModerationClientAndMapperTests
{
    private const string AccessToken = "AT-secret-token-value";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private const string StaffJson = """
        {"listing":{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat - Antakalnis","type":"Found","species":"Cat","status":"Removed","areaText":"Vilnius",
         "occurredOn":"2026-10-14","description":"Friendly","hasChip":true,"sightingOnly":false,"photos":[],"contactShared":{"email":false,"phone":false},
         "createdAt":"2026-10-14T12:00:00+00:00","updatedAt":"2026-10-14T12:00:00+00:00","viewer":{"isAuthor":false,"isStaff":true},
         "exactLocation":{"latitude":54.7234,"longitude":25.3321,"radiusMetres":600},"chipNumber":"985112345678901","removal":{"reason":"Spam","removedAt":"2026-10-15T09:00:00+00:00"},
         "authorEmail":"author@example.com"},
         "reports":[{"id":"7c1d0e52-9b3a-4e68-a0f4-6d2b8c5e1a93","reason":"SpamOrScam","comment":"scam","reporterEmail":"reporter@example.com","createdAt":"2026-10-15T08:00:00+00:00"}],
         "audit":[{"action":"Removed","reason":"Spam","actorEmail":"mod@example.com","occurredAt":"2026-10-15T09:00:00+00:00"}]}
        """;

    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    private MainApiClient Create(StubHttpMessageHandler handler, string? token = AccessToken)
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);
    }

    private static string Problem(string type, int status) => $$"""{"type":"{{type}}","title":"x","status":{{status}},"traceId":"00-abc"}""";

    private static MainFailure Failure(int status, string? code = null, Dictionary<string, string[]>? errors = null, TimeSpan? retryAfter = null) =>
        new(status, code, errors ?? [], retryAfter, null, null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- report ----

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public async Task Report_PostsTheReasonAndCommentAsJson_AndReads201()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, """{"reported":true}""");

        var result = await Create(handler).ReportListingAsync(_id, "OffensiveContent", "bad photo", Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Reported.ShouldBeTrue();
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/reports"));
        sent.Body.ShouldBe("""{"reason":"OffensiveContent","comment":"bad photo"}""");
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S5")]
    public async Task Report_NobodySignedIn_IsASessionEndWithoutAnyRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, """{"reported":true}""");

        var result = await Create(handler, token: null).ReportListingAsync(_id, "Other", null, Ct);

        result.Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S2")]
    [Trait("AC", "FEAT-005/US-6/S3")]
    [Trait("AC", "FEAT-005/US-6/S4")]
    [InlineData(403, "own-listing")]
    [InlineData(409, "already-reported")]
    [InlineData(429, "report-limit")]
    public async Task Report_Refusals_CarryTheStableCode(int status, string code)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem(MainApiClient.ProblemTypePrefix + code, status), retryAfter: status == 429 ? "1800" : null);

        var result = await Create(handler).ReportListingAsync(_id, "Other", null, Ct);

        (result.Failure.StatusCode, result.Failure.Code).ShouldBe((status, code));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public void Failure403WithAStableCode_IsANamedRefusalNotAMissingPermission()
    {
        Failure(403, "own-listing").IsForbidden.ShouldBeFalse();
        Failure(403).IsForbidden.ShouldBeTrue();
    }

    // ---- queue ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public async Task Queue_GetsThePageAndReadsTheItemsWithTheirReasons()
    {
        var handler = StubHttpMessageHandler.Responding(
            HttpStatusCode.OK,
            """{"items":[{"listingId":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat - Antakalnis","type":"Found","species":"Cat","status":"Active","openReportCount":3,"oldestOpenReportAt":"2026-10-15T08:00:00+00:00","reasons":[{"reason":"OffensiveContent","count":2},{"reason":"Other","count":1}]}],"page":2,"pageSize":20,"total":21}""");

        var result = await Create(handler).GetModerationQueueAsync(2, 20, Ct);

        var item = result.Value.Items.ShouldNotBeNull().ShouldHaveSingleItem();
        item.OpenReportCount.ShouldBe(3);
        item.Reasons.ShouldNotBeNull().Select(r => (r.Reason, r.Count)).ShouldBe([("OffensiveContent", 2), ("Other", 1)]);
        result.Value.Total.ShouldBe(21);
        var sent = handler.Requests.Single();
        sent.Method.ShouldBe(HttpMethod.Get);
        sent.Uri.ShouldBe(new Uri("https://main.test/api/moderation/reports?page=2&pageSize=20"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Queue_403_IsForbidden_And503RoleCheckUnavailableIsANamedOutageNotAGenericOne()
    {
        var forbidden = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Forbidden, Problem("https://tools.ietf.org/html/rfc9110#section-15.5.4", 403))).GetModerationQueueAsync(1, 20, Ct);
        forbidden.Failure.IsForbidden.ShouldBeTrue();

        var outage = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, Problem(MainApiClient.ProblemTypePrefix + "role-check-unavailable", 503), retryAfter: "30"))
            .GetModerationQueueAsync(1, 20, Ct);
        outage.Failure.IsRoleCheckOutage.ShouldBeTrue();
        outage.Failure.IsUnavailable.ShouldBeFalse();
        outage.Failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S8")]
    public async Task Queue_NobodySignedIn_IsASessionEndWithoutAnyRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"items":[]}""");

        (await Create(handler, token: null).GetModerationQueueAsync(1, 20, Ct)).Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    // ---- staff view and the three actions ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task StaffListing_ReadsTheStaffShapeTheReportsAndTheAudit_AndNeverPrintsThem()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, StaffJson);

        var result = await Create(handler).GetStaffListingAsync(_id, Ct);

        var view = result.Value;
        view.Listing!.AuthorEmail.ShouldBe("author@example.com");
        view.Listing.ExactLocation.ShouldNotBeNull().Latitude.ShouldBe(54.7234);
        view.Listing.Removal.ShouldNotBeNull().Reason.ShouldBe("Spam");
        view.Reports.ShouldNotBeNull().Single().ReporterEmail.ShouldBe("reporter@example.com");
        view.Audit.ShouldNotBeNull().Single().ActorEmail.ShouldBe("mod@example.com");
        view.ToString().ShouldBe("[redacted]");
        view.Reports![0].ToString().ShouldBe("[redacted]");
        view.Audit![0].ToString().ShouldBe("[redacted]");
        handler.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/moderation/listings/{_id:D}"));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S1")]
    [Trait("AC", "FEAT-005/US-7/S2")]
    [Trait("AC", "FEAT-005/US-7/S3")]
    [InlineData("remove")]
    [InlineData("restore")]
    [InlineData("dismiss-reports")]
    public async Task Actions_PostTheReasonAsJsonToTheirOwnRoute(string action)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, StaffJson);
        var client = Create(handler);

        var result = action switch
        {
            "remove" => await client.RemoveListingAsync(_id, "Offensive content", Ct),
            "restore" => await client.RestoreListingAsync(_id, "Offensive content", Ct),
            _ => await client.DismissReportsAsync(_id, "Offensive content", Ct),
        };

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.Single();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/moderation/listings/{_id:D}/{action}"));
        sent.Body.ShouldBe("""{"reason":"Offensive content"}""");
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    public async Task Actions_EmptyReason_Throws()
    {
        var client = Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK));

        await Should.ThrowAsync<ArgumentException>(() => client.RemoveListingAsync(_id, "", Ct));
        await Should.ThrowAsync<ArgumentException>(() => client.RestoreListingAsync(_id, "", Ct));
        await Should.ThrowAsync<ArgumentException>(() => client.DismissReportsAsync(_id, "", Ct));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S1")]
    [InlineData(409, "listing-not-removable")]
    [InlineData(409, "listing-not-removed")]
    [InlineData(409, "no-open-reports")]
    [InlineData(409, "listing-modified")]
    public async Task Actions_Conflicts_CarryTheStableCode(int status, string code)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem(MainApiClient.ProblemTypePrefix + code, status));

        var result = await Create(handler).RemoveListingAsync(_id, "x", Ct);

        (result.Failure.StatusCode, result.Failure.Code).ShouldBe((status, code));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public async Task Actions_AValidationRefusal_KeepsTheFieldCode()
    {
        var handler = StubHttpMessageHandler.Responding(
            HttpStatusCode.BadRequest,
            """{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"x","status":400,"errors":{"reason":["reason.required"]}}""");

        var result = await Create(handler).RemoveListingAsync(_id, "x", Ct);

        result.Failure.FieldErrors["reason"].ShouldBe(["reason.required"]);
    }

    // ---- the mapper ----

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S2")]
    [Trait("AC", "FEAT-005/US-6/S3")]
    [Trait("AC", "FEAT-005/US-6/S4")]
    [InlineData(409, "already-reported", "You have already reported this listing")]
    [InlineData(403, "own-listing", "You cannot report your own listing.")]
    [InlineData(429, "report-limit", "You have reached the limit of 10 reports per hour. Please try again later.")]
    [InlineData(503, "database-unavailable", "This is temporarily unavailable. Please try again in a moment.")]
    [InlineData(500, null, "Something went wrong. Please reload the page and try again.")]
    public void MapReport_UsesTheStoryTexts(int status, string? code, string expected)
    {
        MainProblemMapper.MapReport(Failure(status, code)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public void MapReport_ADifferentThrottle_NamesTheWait()
    {
        MainProblemMapper.MapReport(Failure(429, "rate-limit", retryAfter: TimeSpan.FromSeconds(45))).ShouldBe("Too many requests. Try again in 45 seconds.");
        MainProblemMapper.MapReport(Failure(429)).ShouldBe(UiText.TooManyRequestsWithoutWait);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void MapReport_ValidationFields_AndAnOutage()
    {
        MainProblemMapper.MapReport(Failure(400, errors: new() { ["comment"] = ["comment.too-long"] })).ShouldBe("Use at most five hundred characters.");
        MainProblemMapper.MapReport(Failure(400, errors: new() { ["reason"] = ["reason.invalid"] })).ShouldBe("Choose a reason.");
        MainProblemMapper.MapReport(Failure(400)).ShouldBe(UiText.BadRequest);
        MainProblemMapper.MapReport(MainFailure.Unavailable(MainUnavailableReason.Timeout)).ShouldBe(UiText.ManageUnavailable);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S1")]
    [Trait("AC", "FEAT-005/US-7/S2")]
    [Trait("AC", "FEAT-005/US-7/S3")]
    [InlineData(409, "listing-not-removable", "This listing is already removed.")]
    [InlineData(409, "listing-not-removed", "This listing is not removed.")]
    [InlineData(409, "no-open-reports", "There are no open reports to dismiss.")]
    [InlineData(409, "listing-modified", "This listing was changed elsewhere. Reload and try again.")]
    [InlineData(409, "something-new", "Something went wrong. Please reload the page and try again.")]
    public void MapModeration_Conflicts_UseOurOwnTexts(int status, string code, string expected)
    {
        MainProblemMapper.MapModeration(Failure(status, code)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public void MapModeration_ReasonProblems_AskForAReason()
    {
        MainProblemMapper.MapModeration(Failure(400, errors: new() { ["reason"] = ["reason.required"] })).ShouldBe("Enter a reason of at most five hundred characters.");
        MainProblemMapper.MapModeration(Failure(400)).ShouldBe(UiText.BadRequest);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public void MapModeration_AuthCannotBeAsked_IsTheStoryTextForEveryKindOfOutage()
    {
        const string expected = "Moderation is temporarily unavailable. Try again later.";

        MainProblemMapper.MapModeration(Failure(503, "role-check-unavailable")).ShouldBe(expected);
        MainProblemMapper.MapModeration(Failure(503, "auth-keys-unavailable")).ShouldBe(expected);
        MainProblemMapper.MapModeration(Failure(503)).ShouldBe(expected);
        MainProblemMapper.MapModeration(MainFailure.Unavailable(MainUnavailableReason.ConnectionFailed)).ShouldBe(expected);
        UiText.ModerationUnavailable.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void MapModeration_NeverShowsATextOfMain()
    {
        var failure = new MainFailure(409, "listing-not-removable", MainFailure.NoFieldErrors, null, "00-trace", null);

        MainProblemMapper.MapModeration(failure).ShouldNotContain("00-trace");
        MainProblemMapper.MapModeration(Failure(429, retryAfter: TimeSpan.FromMinutes(2))).ShouldBe("Too many requests. Try again in 120 seconds.");
    }

    [Theory]
    [InlineData("OffensiveContent", "Offensive content")]
    [InlineData("SpamOrScam", "Spam or scam")]
    [InlineData("WrongOrFake", "Wrong or fake information")]
    [InlineData("Other", "Other")]
    [InlineData("Unknown", "")]
    [InlineData(null, "")]
    public void ReportReasonText_IsTheStoryWording(string? reason, string expected)
    {
        UiText.ReportReasonText(reason).ShouldBe(expected);
    }

    [Fact]
    public void UiText_Moderation_Rows()
    {
        UiText.ReportThanks.ShouldBe("Thank you, a moderator will review this");
        UiText.AlreadyReported.ShouldBe("You have already reported this listing");
        UiText.NoReportedListings.ShouldBe("No reported listings");
        UiText.ReportCount(1).ShouldBe("1 open report");
        UiText.ReportCount(3).ShouldBe("3 open reports");
        UiText.ReportReasonCount("OffensiveContent", 2).ShouldBe("Offensive content (2)");
        UiText.AuditActionText("Removed").ShouldBe("Removed");
        UiText.AuditActionText("Restored").ShouldBe("Restored");
        UiText.AuditActionText("ReportsDismissed").ShouldBe("Reports dismissed");
        UiText.AuditActionText("x").ShouldBe(string.Empty);
        UiText.ReportResolutionText(null).ShouldBe("Open");
        UiText.ReportResolutionText("Removed").ShouldBe("Listing removed");
        UiText.ReportResolutionText("Restored").ShouldBe("Listing restored");
        UiText.ReportResolutionText("Dismissed").ShouldBe("Dismissed");
    }

    [Fact]
    public void Inputs_ValidateTheReasonAndTheLengths()
    {
        new ReportListingInput { Reason = "Other" }.HasReason.ShouldBeTrue();
        new ReportListingInput { Reason = "other" }.HasReason.ShouldBeFalse("Main receives the exact names");
        new ReportListingInput { Reason = "1" }.HasReason.ShouldBeFalse();
        new ReportListingInput { Reason = "Other", Comment = new string('c', 500) }.CommentTooLong.ShouldBeFalse();
        new ReportListingInput { Reason = "Other", Comment = new string('c', 501) }.CommentTooLong.ShouldBeTrue();
        new ReportListingInput { Reason = "Other", Comment = "  " + new string('c', 500) + "  " }.CommentTooLong.ShouldBeFalse();

        new ModerationReasonInput { Reason = "ok" }.IsValid.ShouldBeTrue();
        new ModerationReasonInput { Reason = new string('r', 500) }.IsValid.ShouldBeTrue();
        new ModerationReasonInput { Reason = new string('r', 501) }.IsValid.ShouldBeFalse();
        new ModerationReasonInput { Reason = "   " }.IsValid.ShouldBeFalse();
        new ModerationReasonInput { Reason = null }.IsValid.ShouldBeFalse();
    }
}
