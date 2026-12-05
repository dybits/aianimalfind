using System.Net;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-029 T11: the confirm call of the Main client, the texts and the words for every refusal.</summary>
public sealed class MatchConfirmClientAndTextsTests
{
    private const string AccessToken = "AT-secret-token-value";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _other = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");
    private static readonly Guid _request = Guid.Parse("cccccccc-0000-0000-0000-0000000000aa");
    private static readonly DateTimeOffset _again = new(2026, 10, 29, 14, 30, 0, TimeSpan.Zero);

    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainApiClient Create(StubHttpMessageHandler handler, string? token = AccessToken)
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);
    }

    private static string Problem(string code, int status, string extra = "") =>
        $$"""{"type":"{{MainApiClient.ProblemTypePrefix}}{{code}}","title":"Server text that must never be shown","detail":"secret@example.com","status":{{status}},"traceId":"00-abc"{{extra}}}""";

    private static MainFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null, DateTimeOffset? again = null, Guid? requestId = null, params (string Field, string Code)[] fields) =>
        new(status, code, fields.GroupBy(f => f.Field).ToDictionary(g => g.Key, g => g.Select(f => f.Code).ToArray()), retryAfter, "00-abc", null, again, requestId);

    // ---- the client ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Confirm_PostsTheContractRouteWithTheConsentAndTheBearer_AndReadsThe201()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, $$"""{"status":"Sent","requestId":"{{_request:D}}","confirmedAt":"2026-10-28T10:00:00+00:00","expiresAt":"2026-11-04T10:00:00+00:00"}""");

        var result = await Create(handler).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Status.ShouldBe("Sent");
        result.Value.IsRepeat.ShouldBeFalse();
        result.Value.RequestId.ShouldBe(_request);
        result.Value.ExpiresAt.ShouldBe(new DateTimeOffset(2026, 11, 4, 10, 0, 0, TimeSpan.Zero));
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/matches/{_other:D}/confirmation"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
        sent.Body.ShouldBe("""{"consent":true,"consentVersion":1}""");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public async Task Confirm_ReadsThe200AlreadyConfirmed_AsASuccess()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"status":"AlreadyConfirmed","confirmedAt":"2026-10-27T18:30:00+00:00"}""");

        var result = await Create(handler).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsRepeat.ShouldBeTrue();
        result.Value.RequestId.ShouldBeNull();
        result.Value.ConfirmedAt.ShouldBe(new DateTimeOffset(2026, 10, 27, 18, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S16")]
    public async Task Confirm_WithoutASignedInPerson_Is401_AndSendsNothing()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, "{}");

        var result = await Create(handler, token: null).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.Failure.StatusCode.ShouldBe(401);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public async Task Confirm_Refusal409_KeepsTheCodeAndTheRequestIdOfTheOtherPerson()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem("match-request-received", 409, $$""","requestId":"{{_request:D}}" """));

        var result = await Create(handler).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.Failure.StatusCode.ShouldBe(409);
        result.Failure.Code.ShouldBe("match-request-received");
        result.Failure.RequestId.ShouldBe(_request);
    }

    [Theory]
    [InlineData("\"not-a-guid\"")]
    [InlineData("12")]
    [InlineData("\"00000000-0000-0000-0000-000000000000\"")]
    public async Task Confirm_ARequestIdThatIsNotARealGuid_IsIgnored(string value)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem("match-request-received", 409, $""","requestId":{value}"""));

        var result = await Create(handler).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.Failure.Code.ShouldBe("match-request-received");
        result.Failure.RequestId.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S13")]
    public async Task Confirm_Cooldown_KeepsTheTime_AndNoBodyTextOfMainIsKept()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem("contact-cooldown", 409, ""","availableAgainAt":"2026-10-29T14:30:00Z" """));

        var result = await Create(handler).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.Failure.AvailableAgainAt.ShouldBe(_again);
        result.Failure.ToString().ShouldNotContain("secret@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S9")]
    public async Task Confirm_Refusal429_KeepsTheWait()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem("contact-daily-limit", 429, ""","availableAgainAt":"2026-10-29T14:30:00Z" """), retryAfter: "120");

        var result = await Create(handler).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.Failure.Code.ShouldBe("contact-daily-limit");
        result.Failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(120));
    }

    [Fact]
    public async Task Confirm_AServerError_IsUnavailable()
    {
        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError)).ConfirmMatchAsync(_id, _other, true, 1, Ct);

        result.Failure.IsUnavailable.ShouldBeTrue();
    }

    [Fact]
    public async Task Confirm_ABody200ForAnOtherOperation_IsStillNotASuccess()
    {
        // Only the confirm call treats 200 like 201; the contact request create keeps its single success status.
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","status":"Open","createdAt":"2026-10-28T10:00:00+00:00","expiresAt":"2026-11-04T10:00:00+00:00"}""");

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_other], true, 1), Ct);

        result.IsSuccess.ShouldBeFalse();
    }

    // ---- texts ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void TheConsentVersion_IsTheDefaultOfMain()
    {
        MatchConfirmTexts.ConsentVersion.ShouldBe(1);
        var options = File.ReadAllText(Path.GetFullPath(Path.Combine(SourceTree.WebProject, "..", "..", "Services", "Main", "Main.Application", "ContactRequests", "ContactRequestsOptions.cs")));
        options.ShouldContain("public int MatchConsentVersion { get; set; } = 1;");
    }

    [Theory]
    [InlineData("Found", "This is my pet", "I agree to share my e-mail address if the finder accepts", "Sent. The finder has 7 days to answer.")]
    [InlineData("Lost", "This is the pet I found", "I agree to share my e-mail address if the owner accepts", "Sent. The owner has 7 days to answer.")]
    [Trait("AC", "FEAT-029/US-1/S2")]
    public void TheLabels_FollowTheTypeOfTheCounterpart(string counterpartType, string summary, string consent, string sent)
    {
        MatchConfirmTexts.Summary(counterpartType).ShouldBe(summary);
        MatchConfirmTexts.ConsentLabel(counterpartType).ShouldBe(consent);
        MatchConfirmTexts.Sent(counterpartType).ShouldBe(sent);
    }

    [Fact]
    public void TheHint_NamesTheOwnListing_AndFallsBackWithoutATitle()
    {
        MatchConfirmTexts.Hint("Lost cat - Antakalnis").ShouldBe("Only your e-mail address is shared, and only if they accept. Your listing \"Lost cat - Antakalnis\" is shown to them.");
        MatchConfirmTexts.Hint(null).ShouldBe("Only your e-mail address is shared, and only if they accept. Your listing is shown to them.");
    }

    [Fact]
    public void TheStateTexts_AreFixedSentences()
    {
        MatchConfirmTexts.ConfirmedOn("Found", new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero)).ShouldBe("You said this is your pet on 12 October 2026.");
        MatchConfirmTexts.ConfirmedOn("Lost", new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero)).ShouldBe("You said this is the pet you found on 12 October 2026.");
        MatchConfirmTexts.TryAgainAfter(_again).ShouldBe("Try again after 29 October 2026, 14:30 UTC.");
        MatchConfirmTexts.TryAgainAfter(null).ShouldBe("Try again a little later.");
        MatchConfirmTexts.AlreadyConfirmed(new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero)).ShouldBe("You already confirmed this on 12 October 2026.");
        MatchConfirmTexts.AlreadyConfirmed(null).ShouldBe("You already confirmed this.");
        MatchConfirmTexts.RequestLink(_request).ShouldBe($"/my/contact-requests/{_request:D}");
    }

    // ---- the mapper ----

    [Theory]
    [InlineData(409, "listing-not-contactable", "This listing is no longer accepting contact.")]
    [InlineData(409, "listing-not-active", "This listing is no longer accepting contact.")]
    [InlineData(409, "match-dismissed", "You hid this match as \"Not the same animal\". Undo that first.")]
    [InlineData(409, "contact-request-open", "You already have an open request for this listing.")]
    [InlineData(409, "contact-already-shared", "You already exchanged e-mails about this listing.")]
    [InlineData(409, "try-again", "Your previous request is still being processed. Please try again in a moment.")]
    [InlineData(409, "something-new", "Something went wrong. Please reload the page and try again.")]
    [InlineData(409, null, "Something went wrong. Please reload the page and try again.")]
    [InlineData(404, "match-not-found", "This match is no longer available.")]
    [InlineData(404, "listing-not-found", "This match is no longer available.")]
    [InlineData(403, "email-not-verified", "Verify your e-mail first")]
    [InlineData(503, "database-unavailable", "Contact requests are temporarily unavailable. Please try again in a moment.")]
    [InlineData(500, null, "Something went wrong. Please reload the page and try again.")]
    [Trait("AC", "FEAT-029/US-1/S9")]
    public void MapMatchConfirm_EveryCode_IsOneFixedSentence(int status, string? code, string expected)
    {
        var failure = MainProblemMapper.MapMatchConfirm(Failure(status, code), "Found");

        failure.Errors.Summary.ShouldBe([expected]);
        failure.ReceivedRequestId.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S13")]
    public void MapMatchConfirm_Cooldown_NamesTheTime() =>
        MainProblemMapper.MapMatchConfirm(Failure(409, "contact-cooldown", again: _again), "Found").Errors.Summary.ShouldBe(["Try again after 29 October 2026, 14:30 UTC."]);

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public void MapMatchConfirm_RequestReceived_CarriesTheLinkTarget() =>
        MainProblemMapper.MapMatchConfirm(Failure(409, "match-request-received", requestId: _request), "Found").ShouldBe(
            new MatchConfirmFailure(ListingFormErrors.OfSummary("The other person already marked this as a match. Answer their request instead."), _request),
            new MatchConfirmFailureComparer());

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S9")]
    public void MapMatchConfirm_DailyLimit_NamesTheTime_AndKeepsTheWait()
    {
        var errors = MainProblemMapper.MapMatchConfirm(Failure(429, "contact-daily-limit", retryAfter: TimeSpan.FromHours(2), again: _again), "Found").Errors;

        errors.Summary.ShouldBe(["Daily limit reached. Try again after 29 October 2026, 14:30 UTC."]);
        errors.RetryAfter.ShouldBe(TimeSpan.FromHours(2));
    }

    [Fact]
    public void MapMatchConfirm_OtherThrottle_UsesTheGeneralWait() =>
        MainProblemMapper.MapMatchConfirm(Failure(429, null, retryAfter: TimeSpan.FromSeconds(30)), "Found").Errors.Summary.ShouldHaveSingleItem().ShouldStartWith("Too many requests.");

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S4")]
    public void MapMatchConfirm_ConsentCodes_AreShownNextToTheField()
    {
        var required = MainProblemMapper.MapMatchConfirm(Failure(400, fields: ("consent", "consent.required")), "Lost").Errors;
        var changed = MainProblemMapper.MapMatchConfirm(Failure(400, fields: ("consentVersion", "consentVersion.unknown")), "Lost").Errors;

        required.Fields["consent"].ShouldBe(["Please agree to share your e-mail if the owner accepts."]);
        required.Summary.ShouldBeEmpty();
        changed.Fields["consent"].ShouldBe(["The agreement text has changed. Please reload the page and try again."]);
    }

    [Fact]
    public void MapMatchConfirm_AnUnknownBadRequest_IsTheGeneralBadRequest() =>
        MainProblemMapper.MapMatchConfirm(Failure(400, fields: ("counterpartId", "counterpartId.invalid"))).Errors.Summary.ShouldBe(["We could not read your request. Please try again."]);

    [Fact]
    public void MapMatchConfirm_NoAnswer_IsTheOutageSentence() =>
        MainProblemMapper.MapMatchConfirm(MainFailure.Unavailable(MainUnavailableReason.Timeout)).Errors.Summary.ShouldBe(["Contact requests are temporarily unavailable. Please try again in a moment."]);

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public void MapDismiss_ConfirmedPair_HasItsOwnSentence_EverythingElseTheGeneralOne()
    {
        MainProblemMapper.MapDismiss(Failure(409, "match-confirmed")).ShouldBe("You already said this is a match, so it cannot be hidden.");
        MainProblemMapper.MapDismiss(Failure(409, "try-again")).ShouldBe(AIAnimalFind.Web.Auth.UiText.MatchActionFailed);
        MainProblemMapper.MapDismiss(MainFailure.Unavailable(MainUnavailableReason.Timeout)).ShouldBe(AIAnimalFind.Web.Auth.UiText.MatchActionFailed);
    }

    private sealed class MatchConfirmFailureComparer : IEqualityComparer<MatchConfirmFailure>
    {
        public bool Equals(MatchConfirmFailure? x, MatchConfirmFailure? y) =>
            x is not null && y is not null && x.ReceivedRequestId == y.ReceivedRequestId && x.Errors.Summary.SequenceEqual(y.Errors.Summary);

        public int GetHashCode(MatchConfirmFailure obj) => obj.ReceivedRequestId.GetHashCode();
    }
}
