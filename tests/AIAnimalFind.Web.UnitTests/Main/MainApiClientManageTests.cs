using System.Net;
using System.Text;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The PR 2 calls of the Main client: edit, close, reopen, delete and contact (US-2, US-3).</summary>
public sealed class MainApiClientManageTests
{
    private const string AccessToken = "AT-secret-token-value";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private const string ListingJson = """
        {"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat - Antakalnis","type":"Found","species":"Cat","status":"Active","areaText":"Vilnius",
         "occurredOn":"2026-10-14","description":"Friendly","hasChip":false,"sightingOnly":false,"photos":[],"contactShared":{"email":true,"phone":true},
         "createdAt":"2026-10-14T12:00:00+00:00","updatedAt":"2026-10-14T12:00:00+00:00","viewer":{"isAuthor":true,"isStaff":false},
         "exactLocation":{"latitude":54.7234,"longitude":25.3321,"radiusMetres":600},"version":"AAAAAAAAB9E=",
         "contactSettings":{"showEmail":true,"showPhone":true,"phone":"+37060000000"}}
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

    // ---- edit ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Edit_Ok_SendsAPutMultipartWithTheFieldsTheRemovedIdsAndTheNewFilesAndUsesTheUploadAuthorisation()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson);
        var request = new EditListingRequest(
            _id,
            new Dictionary<string, string> { ["version"] = "AAAAAAAAB9E=", ["description"] = "New text", ["showPhone"] = "true", ["phone"] = "+37060000000" },
            [_photo],
            [new PhotoFile(() => new MemoryStream(Encoding.ASCII.GetBytes("JPEGDATA")), 8)]);

        var result = await Create(handler).EditListingAsync(request, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ContactSettings.ShouldNotBeNull().Phone.ShouldBe("+37060000000");
        result.Value.ExactLocation.ShouldNotBeNull().RadiusMetres.ShouldBe(600);
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Put);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
        var body = sent.Body.ShouldNotBeNull();
        body.ShouldContain("name=version");
        body.ShouldContain("New text");
        body.ShouldContain("name=removePhotoIds");
        body.ShouldContain(_photo.ToString("D"));
        body.ShouldContain("name=photos");
        body.ShouldContain("JPEGDATA");
        body.ShouldNotContain(".jpg", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Edit_NobodySignedIn_IsASessionEndWithoutAnyRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson);

        var result = await Create(handler, token: null).EditListingAsync(new EditListingRequest(_id, new Dictionary<string, string>(), [], []), TestContext.Current.CancellationToken);

        result.Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S8")]
    [InlineData(409, "listing-modified")]
    [InlineData(409, "listing-not-editable")]
    public async Task Edit_Conflict_CarriesTheStableCode(int status, string code)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem(MainApiClient.ProblemTypePrefix + code, status));

        var result = await Create(handler).EditListingAsync(new EditListingRequest(_id, new Dictionary<string, string>(), [], []), TestContext.Current.CancellationToken);

        (result.Failure.StatusCode, result.Failure.Code).ShouldBe((status, code));
    }

    // ---- close / reopen / delete ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public async Task Close_PostsTheReasonAsJson()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson);

        var result = await Create(handler).CloseListingAsync(_id, "Reunited", TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.Single();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/close"));
        sent.Body.ShouldBe("""{"reason":"Reunited"}""");
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    public async Task Close_EmptyReason_Throws()
    {
        await Should.ThrowAsync<ArgumentException>(() => Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK)).CloseListingAsync(_id, "", TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public async Task Reopen_PostsWithoutABody()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson);

        var result = await Create(handler).ReopenListingAsync(_id, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.Single();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/reopen"));
        sent.Body.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Reopen_ActiveLimit_IsAConflictWithTheStableCode()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem(MainApiClient.ProblemTypePrefix + "active-listing-limit", 409));

        var result = await Create(handler).ReopenListingAsync(_id, TestContext.Current.CancellationToken);

        result.Failure.Code.ShouldBe("active-listing-limit");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_NoContent_IsSuccessWithoutReadingABody()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);

        var result = await Create(handler).DeleteListingAsync(_id, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.Single();
        sent.Method.ShouldBe(HttpMethod.Delete);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}"));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S5")]
    [InlineData(404)]
    [InlineData(401)]
    [InlineData(429)]
    public async Task Delete_Refusals_AreFailures(int status)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem("https://tools.ietf.org/html/rfc9110#section-15.5.5", status), status == 429 ? "30" : null);

        var result = await Create(handler).DeleteListingAsync(_id, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.StatusCode.ShouldBe(status);
    }

    [Fact]
    public async Task Delete_NobodySignedIn_IsASessionEnd()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);

        (await Create(handler, token: null).DeleteListingAsync(_id, TestContext.Current.CancellationToken)).Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    // ---- contact ----

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    public async Task Contact_Ok_ReadsTheSharedValuesWithTheBearerToken()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"email":"author@example.com","phone":"+37060000000"}""");

        var result = await Create(handler).GetContactAsync(_id, TestContext.Current.CancellationToken);

        result.Value.Email.ShouldBe("author@example.com");
        result.Value.Phone.ShouldBe("+37060000000");
        var sent = handler.Requests.Single();
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/contact"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public async Task Contact_EmptyObject_IsNothingShared()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");

        var result = await Create(handler).GetContactAsync(_id, TestContext.Current.CancellationToken);

        result.Value.ShouldBe(new ContactWire(null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    public async Task Contact_Visitor_NeverReachesMain()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");

        var result = await Create(handler, token: null).GetContactAsync(_id, TestContext.Current.CancellationToken);

        result.Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S6")]
    public async Task Contact_RateLimited_KeepsTheWait()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem("https://aianimalfind.dev/problems/rate-limit", 429), "120");

        var result = await Create(handler).GetContactAsync(_id, TestContext.Current.CancellationToken);

        result.Failure.StatusCode.ShouldBe(429);
        result.Failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(120));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    public async Task Contact_Values_AreNeverLoggedNorPrinted()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"email":"author@example.com","phone":"+37060000000"}""");
        var result = await Create(handler).GetContactAsync(_id, TestContext.Current.CancellationToken);

        result.Value.ToString().ShouldBe("[redacted]");
        _logger.Collector.GetSnapshot().Select(record => record.Message).ShouldAllBe(message => !message.Contains("author@example.com") && !message.Contains("+37060000000"));

        var failing = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, "author@example.com +37060000000");
        await Create(failing).GetContactAsync(_id, TestContext.Current.CancellationToken);
        _logger.Collector.GetSnapshot().Where(record => record.Level >= LogLevel.Warning).ShouldAllBe(record => !record.Message.Contains("author@example.com"));
    }
}
