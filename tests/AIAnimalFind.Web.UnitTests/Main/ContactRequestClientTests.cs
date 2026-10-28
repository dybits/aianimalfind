using System.Net;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The FEAT-011 calls of the Main client (T30): routes, Bearer, the 64 KB cap, status mapping and the "try again at" time.</summary>
public sealed class ContactRequestClientTests
{
    private const string AccessToken = "AT-secret-token-value";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _mine = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _mine2 = Guid.Parse("0b6e8f31-91c2-4a7d-b5e0-6d3c2f1a4e58");

    private const string CardJson = """{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat","type":"Found","species":"Cat","areaText":"Vilnius","occurredOn":"2026-10-14","sightingOnly":false,"available":true}""";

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

    private static string Problem(string code, int status, string extra = "") =>
        $$"""{"type":"{{MainApiClient.ProblemTypePrefix}}{{code}}","title":"Server text that must never be shown","detail":"secret@example.com","status":{{status}},"traceId":"00-abc"{{extra}}}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // ---- the routes ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Eligibility_GetsTheContractRouteWithTheBearerAndReadsTheState()
    {
        var json = $$"""{"state":"Available","eligibleListings":[{{CardJson}}]}""";
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, json);

        var result = await Create(handler).GetContactEligibilityAsync(_id, Cancel);

        result.IsSuccess.ShouldBeTrue();
        result.Value.State.ShouldBe("Available");
        result.Value.EligibleListings.ShouldNotBeNull().ShouldHaveSingleItem().Title.ShouldBe("Found cat");
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Get);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/contact-eligibility"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Create_PostsTheCamelCaseJsonOfTheContractAndReadsThe201()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, """{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","status":"Open","createdAt":"2026-10-28T10:00:00+00:00","expiresAt":"2026-11-04T10:00:00+00:00"}""");

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine, _mine2], true, 1), Cancel);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Id.ShouldBe(_id);
        result.Value.ExpiresAt.ShouldBe(new DateTimeOffset(2026, 11, 4, 10, 0, 0, TimeSpan.Zero));
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri("https://main.test/api/contact-requests"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
        sent.Body.ShouldBe($$"""{"listingId":"{{_id:D}}","attachedListingIds":["{{_mine:D}}","{{_mine2:D}}"],"consent":true,"consentVersion":1}""");
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S11")]
    [InlineData("received", 1)]
    [InlineData("sent", 3)]
    public async Task List_GetsTheBoxAndThePage(string box, int page)
    {
        var json = $$"""{"items":[{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","box":"{{box}}","status":"Open","createdAt":"2026-10-28T10:00:00+00:00","expiresAt":"2026-11-04T10:00:00+00:00","target":{{CardJson}},"attachedCount":2}],"page":{{page}},"pageSize":20,"total":41}""";
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, json);

        var result = await Create(handler).GetContactRequestsAsync(box, page, Cancel);

        result.Value.Items.ShouldNotBeNull().ShouldHaveSingleItem().AttachedCount.ShouldBe(2);
        result.Value.Total.ShouldBe(41);
        handler.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/my/contact-requests?box={box}&page={page}"));
    }

    [Fact]
    public async Task Summary_GetsTheSummaryRoute()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"receivedOpen":4}""");

        var result = await Create(handler).GetContactSummaryAsync(Cancel);

        result.Value.ReceivedOpen.ShouldBe(4);
        handler.Requests.Single().Uri.ShouldBe(new Uri("https://main.test/api/my/contact-requests/summary"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S5")]
    public async Task Detail_AuthorView_HasTheAttachedCards_RequesterView_HasNone()
    {
        var author = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"id":"{{_id}}","status":"Open","createdAt":"2026-10-28T10:00:00+00:00","expiresAt":"2026-11-04T10:00:00+00:00","target":{{CardJson}},"attached":[{{CardJson}},{"id":"{{_mine}}","available":false}]}""");
        var requester = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"id":"{{_id}}","status":"NotAccepted","createdAt":"2026-10-28T10:00:00+00:00","target":{{CardJson}}}""");

        var authorView = (await Create(author).GetContactRequestAsync(_id, Cancel)).Value;
        var requesterView = (await Create(requester).GetContactRequestAsync(_id, Cancel)).Value;

        authorView.IsAuthorView.ShouldBeTrue();
        authorView.Attached.ShouldNotBeNull().Count.ShouldBe(2);
        authorView.Attached![1].Available.ShouldBeFalse();
        requesterView.IsAuthorView.ShouldBeFalse();
        requesterView.Status.ShouldBe("NotAccepted");
        author.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/my/contact-requests/{_id:D}"));
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [InlineData("accept")]
    [InlineData("decline")]
    [InlineData("withdraw")]
    public async Task Answer_PostsAnEmptyJsonObjectToTheActionRoute(string action)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"status":"Accepted","changed":true,"emailDelivery":"Pending"}""");
        var client = Create(handler);

        var result = await (action switch
        {
            "accept" => client.AcceptContactRequestAsync(_id, Cancel),
            "decline" => client.DeclineContactRequestAsync(_id, Cancel),
            _ => client.WithdrawContactRequestAsync(_id, Cancel),
        });

        result.Value.Changed.ShouldBeTrue();
        result.Value.EmailDelivery.ShouldBe("Pending");
        var sent = handler.Requests.Single();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/my/contact-requests/{_id:D}/{action}"));
        sent.Body.ShouldBe("{}");
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    // ---- nobody signed in ----

    [Fact]
    public async Task EveryCall_NobodySignedIn_IsASessionEndWithoutAnyRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");
        var client = Create(handler, token: null);

        (await client.GetContactEligibilityAsync(_id, Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine], true, 1), Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.GetContactRequestsAsync("sent", 1, Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.GetContactSummaryAsync(Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.GetContactRequestAsync(_id, Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.AcceptContactRequestAsync(_id, Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.DeclineContactRequestAsync(_id, Cancel)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.WithdrawContactRequestAsync(_id, Cancel)).Failure.IsSessionEnded.ShouldBeTrue();

        handler.Requests.ShouldBeEmpty();
    }

    // ---- status mapping ----

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S12")]
    [InlineData(409, "listing-not-contactable")]
    [InlineData(409, "own-listing")]
    [InlineData(409, "attachment-not-eligible")]
    [InlineData(409, "contact-request-open")]
    [InlineData(409, "contact-already-shared")]
    [InlineData(409, "try-again")]
    [InlineData(401, "account-deleted")]
    [InlineData(404, "contact-request-not-found")]
    [InlineData(503, "database-unavailable")]
    public async Task Refusals_CarryTheStatusAndTheStableCode_AndNoServerText(int status, string code)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem(code, status));

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine], true, 1), Cancel);

        (result.Failure.StatusCode, result.Failure.Code).ShouldBe((status, code));
        result.Failure.IsUnavailable.ShouldBeFalse();
        result.Failure.ToString().ShouldNotContain("secret@example.com");
        result.Failure.ToString().ShouldNotContain("Server text");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S9")]
    public async Task Cooldown_ReadsTheAvailableAgainTimeOfTheProblem()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem("contact-cooldown", 409, ",\"availableAgainAt\":\"2026-10-29T14:30:00+00:00\""));

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine], true, 1), Cancel);

        result.Failure.Code.ShouldBe("contact-cooldown");
        result.Failure.AvailableAgainAt.ShouldBe(new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S10")]
    public async Task DailyLimit_ReadsTheTimeAndTheRetryAfter()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem("contact-daily-limit", 429, ",\"availableAgainAt\":\"2026-10-29T14:30:00Z\""), retryAfter: "3600");

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine], true, 1), Cancel);

        result.Failure.Code.ShouldBe("contact-daily-limit");
        result.Failure.RetryAfter.ShouldBe(TimeSpan.FromHours(1));
        result.Failure.AvailableAgainAt.ShouldBe(new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("\"not a date\"")]
    [InlineData("12345")]
    [InlineData("null")]
    public async Task Cooldown_AnUnreadableTime_IsIgnoredAndTheCodeStays(string value)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem("contact-cooldown", 409, ",\"availableAgainAt\":" + value));

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine], true, 1), Cancel);

        result.Failure.Code.ShouldBe("contact-cooldown");
        result.Failure.AvailableAgainAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S3")]
    public async Task BadRequest_KeepsOnlyWellFormedFieldCodes()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, Problem("validation", 400, ",\"errors\":{\"consent\":[\"consent.required\"],\"attachments\":[\"attachments.too-many\",\"Not a code!\"],\"bad field\":[\"x.y\"]}"));

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [], false, 1), Cancel);

        result.Failure.FieldErrors["consent"].ShouldBe(["consent.required"]);
        result.Failure.FieldErrors["attachments"].ShouldBe(["attachments.too-many"]);
        result.Failure.FieldErrors.ShouldNotContainKey("bad field");
    }

    // ---- unusable answers ----

    [Fact]
    public async Task Success_WithInvalidJson_IsAnInvalidResponse()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{ not json");

        var result = await Create(handler).GetContactSummaryAsync(Cancel);

        result.Failure.IsUnavailable.ShouldBeTrue();
        result.Failure.Reason.ShouldBe(MainUnavailableReason.InvalidResponse);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public async Task Success_LargerThan64KB_IsRefusedBeforeItIsRead()
    {
        var padding = new string('x', (int)MainApiClient.MaxContactResponseBytes + 10);
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"receivedOpen":1,"padding":"{{padding}}"}""");

        var result = await Create(handler).GetContactSummaryAsync(Cancel);

        result.Failure.IsUnavailable.ShouldBeTrue();
        result.Failure.Reason.ShouldBe(MainUnavailableReason.ConnectionFailed);
    }

    [Fact]
    public async Task Success_JustUnder64KB_IsRead()
    {
        var padding = new string('x', 60 * 1024);
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"receivedOpen":7,"padding":"{{padding}}"}""");

        var result = await Create(handler).GetContactSummaryAsync(Cancel);

        result.Value.ReceivedOpen.ShouldBe(7);
    }

    [Fact]
    public async Task Timeout_IsUnavailable_NotAnException()
    {
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromMilliseconds(50), UploadTimeout = TimeSpan.FromSeconds(90) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AccessToken);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        var client = new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);

        var result = await client.GetContactSummaryAsync(Cancel);

        result.Failure.Reason.ShouldBe(MainUnavailableReason.Timeout);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Privacy")]
    public async Task UnexpectedFailures_NeverLogTheTokenOrTheServerText()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, Problem("boom", 500));

        var result = await Create(handler).CreateContactRequestAsync(new CreateContactRequestWire(_id, [_mine], true, 1), Cancel);

        result.Failure.IsUnavailable.ShouldBeTrue();
        var logged = string.Join(' ', _logger.Collector.GetSnapshot().Select(r => r.Message));
        logged.ShouldNotBeEmpty();
        logged.ShouldNotContain(AccessToken);
        logged.ShouldNotContain("secret@example.com");
        logged.ShouldNotContain("Server text");
    }
}
