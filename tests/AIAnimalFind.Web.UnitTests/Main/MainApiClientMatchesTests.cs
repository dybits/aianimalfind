using System.Net;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-017 T18: the matches calls of the Main client (routes with listing ids only, Bearer token, tolerant reads).</summary>
public sealed class MainApiClientMatchesTests
{
    private const string AccessToken = "AT-secret-token-value";
    private const string Chip = "981020000123456";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _other = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");

    private const string CardJson = """
        {"listingId":"c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37","kind":"Chip","title":"Found cat - Antakalnis","type":"Found","species":"Cat","occurredOn":"2026-10-14",
         "areaText":"Vilnius, Antakalnis","thumbnailPhotoId":"a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47","scorePercent":100,"distanceBand":"Under1Km","daysApart":2,
         "reasons":["SameMicrochip","SomethingNewFromAFutureVersion"]}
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task ChipMatches_Ok_GetsTheRouteWithTheBearerAndReadsCardsAndUnknownCodes()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"items":[{{CardJson}}],"moreCount":3}""");

        var result = await Create(handler).GetChipMatchesAsync(_id, Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.MoreCount.ShouldBe(3);
        var card = result.Value.Items!.Single();
        card.ListingId.ShouldBe(_other);
        card.Reasons.ShouldBe(["SameMicrochip", "SomethingNewFromAFutureVersion"]);
        card.ScorePercent.ShouldBe(100);
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Get);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/chip-matches"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
        sent.Body.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task Matches_Ok_ReadsTheStateAndAnUnknownStateStringDoesNotThrow()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"analysisState":"ABrandNewState","notice":"DifferentAnimalPhoto","chipItems":[{{CardJson}}],"moreChipMatches":0,"items":[]}""");

        var result = await Create(handler).GetMatchesAsync(_id, 0, Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.AnalysisState.ShouldBe("ABrandNewState");
        result.Value.Notice.ShouldBe("DifferentAnimalPhoto");
        result.Value.ChipItems!.Count.ShouldBe(1);
        handler.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/matches?tier=0"));
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S4")]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(17)]
    public async Task Matches_CarriesTheTierInTheQuery(int tier)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[]}""");

        await Create(handler).GetMatchesAsync(_id, tier, Ct);

        handler.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/matches?tier={tier}"));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S2")]
    public async Task Matches_ReadsTheTierFields()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[{{CardJson}}],"shownTier":1,"hiddenCount":2,"nextTier":3}""");

        var wire = (await Create(handler).GetMatchesAsync(_id, 1, Ct)).Value;

        (wire.ShownTier, wire.HiddenCount, wire.NextTier).ShouldBe((1, 2, 3));
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task Matches_ReadsTheDismissedItems_AnOlderMainOrAnEmptyAnswerGivesNullOrEmpty()
    {
        var withItems = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[],"dismissedItems":[{{CardJson}}]}""");
        var empty = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[],"dismissedItems":[]}""");
        var older = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[]}""");

        (await Create(withItems).GetMatchesAsync(_id, 0, Ct)).Value.DismissedItems.ShouldNotBeNull().Count.ShouldBe(1);
        (await Create(empty).GetMatchesAsync(_id, 0, Ct)).Value.DismissedItems.ShouldNotBeNull().ShouldBeEmpty();
        (await Create(older).GetMatchesAsync(_id, 0, Ct)).Value.DismissedItems.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S4")]
    public async Task Matches_FromAnOlderMain_DefaultsTheTierFields()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[]}""");

        var wire = (await Create(handler).GetMatchesAsync(_id, 0, Ct)).Value;

        (wire.ShownTier, wire.HiddenCount, wire.NextTier).ShouldBe((0, 0, null));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S4")]
    public async Task Matches_400ForTheTier_IsAFailureThePageCanRecognise()
    {
        var handler = StubHttpMessageHandler.Responding(
            HttpStatusCode.BadRequest,
            """{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{"tier":["tier.invalid"]},"traceId":"00-abc"}""");

        var result = await Create(handler).GetMatchesAsync(_id, 99, Ct);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.StatusCode.ShouldBe(400);
        result.Failure.FieldErrors.ShouldContainKey("tier");
        result.Failure.IsUnavailable.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_NoContent_PostsTheRouteWithoutABody()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);

        var result = await Create(handler).DismissMatchAsync(_id, _other, Ct);

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Post);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/matches/{_other:D}/dismissal"));
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
        sent.Body.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Undo_NoContent_DeletesTheRoute()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);

        var result = await Create(handler).UndoDismissalAsync(_id, _other, Ct);

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Delete);
        sent.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{_id:D}/matches/{_other:D}/dismissal"));
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-9/S4")]
    [InlineData(401, "chip")]
    [InlineData(404, "chip")]
    [InlineData(409, "chip")]
    [InlineData(429, "chip")]
    [InlineData(503, "chip")]
    [InlineData(404, "matches")]
    [InlineData(409, "matches")]
    [InlineData(404, "dismiss")]
    [InlineData(409, "dismiss")]
    [InlineData(404, "undo")]
    [InlineData(503, "undo")]
    public async Task Refusals_AreMappedToTheFailureWithTheStatusAndTheCode(int status, string call)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem("https://aianimalfind.dev/problems/listing-not-active", status), status == 429 ? "30" : null);
        var client = Create(handler);

        var failure = call switch
        {
            "chip" => (await client.GetChipMatchesAsync(_id, Ct)).Failure,
            "matches" => (await client.GetMatchesAsync(_id, 0, Ct)).Failure,
            "dismiss" => (await client.DismissMatchAsync(_id, _other, Ct)).Failure,
            _ => (await client.UndoDismissalAsync(_id, _other, Ct)).Failure,
        };

        failure.StatusCode.ShouldBe(status);
        if (status is 404 or 409)
        {
            failure.Code.ShouldBe("listing-not-active");
        }

        if (status == 429)
        {
            failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        }
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-9/S4")]
    [InlineData(200)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task StaffMatches_RouteAndFailures(int status)
    {
        var handler = StubHttpMessageHandler.Responding(
            (HttpStatusCode)status,
            status == 200 ? $$"""{"analysisState":"Analysed","chipItems":[],"moreChipMatches":0,"items":[{{CardJson}}]}""" : Problem("https://aianimalfind.dev/problems/listing-not-found", status),
            status == 429 ? "30" : null);

        var result = await Create(handler).GetStaffMatchesAsync(_id, Ct);

        handler.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/moderation/listings/{_id:D}/matches"));
        handler.Requests.Single().Method.ShouldBe(HttpMethod.Get);
        handler.Requests.Single().Authorization.ShouldBe($"Bearer {AccessToken}");
        if (status == 200)
        {
            result.IsSuccess.ShouldBeTrue();
            result.Value.Items!.Count.ShouldBe(1);
        }
        else
        {
            result.Failure.StatusCode.ShouldBe(status);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task NobodySignedIn_IsASessionEndWithoutAnyRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");
        var client = Create(handler, token: null);

        (await client.GetChipMatchesAsync(_id, Ct)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.GetMatchesAsync(_id, 0, Ct)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.DismissMatchAsync(_id, _other, Ct)).Failure.IsSessionEnded.ShouldBeTrue();
        (await client.UndoDismissalAsync(_id, _other, Ct)).Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S9")]
    public async Task CreateAndEdit_ParseChipMatchFound_AndAbsentMeansNull()
    {
        const string withFlag = """
            {"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Lost cat","type":"Lost","species":"Cat","status":"Active","areaText":"Vilnius","occurredOn":"2026-10-14",
             "hasChip":true,"sightingOnly":false,"photos":[],"createdAt":"2026-10-14T12:00:00+00:00","updatedAt":"2026-10-14T12:00:00+00:00","chipMatchFound":true}
            """;
        var created = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Created, withFlag))
            .CreateListingAsync(new NewListingRequest(new Dictionary<string, string>(), []), Ct);
        var edited = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, withFlag.Replace("\"chipMatchFound\":true", "\"chipMatchFound\":false", StringComparison.Ordinal)))
            .EditListingAsync(new EditListingRequest(_id, new Dictionary<string, string>(), [], []), Ct);
        var fetched = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, withFlag.Replace(",\"chipMatchFound\":true", string.Empty, StringComparison.Ordinal)))
            .GetListingAsync(_id, Ct);

        created.Value.ChipMatchFound.ShouldBe(true);
        edited.Value.ChipMatchFound.ShouldBe(false);
        fetched.Value.ChipMatchFound.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public async Task NoRequestEverContainsTheChip_ExceptTheMultipartFieldOfCreateAndEdit()
    {
        var matches = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"items":[],"moreCount":0}""");
        var client = Create(matches);
        await client.GetChipMatchesAsync(_id, Ct);
        await client.GetMatchesAsync(_id, 0, Ct);
        var dismiss = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);
        await Create(dismiss).DismissMatchAsync(_id, _other, Ct);
        await Create(dismiss).UndoDismissalAsync(_id, _other, Ct);

        foreach (var request in matches.Requests.Concat(dismiss.Requests))
        {
            (request.Uri?.ToString() ?? string.Empty).ShouldNotContain(Chip);
            request.Uri!.Query.ShouldMatch(@"^(\?tier=\d+)?$");
            (request.Body ?? string.Empty).ShouldNotContain(Chip);
        }

        var create = StubHttpMessageHandler.Responding(HttpStatusCode.Created, """{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10"}""");
        await Create(create).CreateListingAsync(new NewListingRequest(new Dictionary<string, string> { ["chipNumber"] = Chip }, []), Ct);
        var sent = create.Requests.Single();
        sent.Uri!.ToString().ShouldNotContain(Chip);
        sent.Body.ShouldNotBeNull().ShouldContain("name=chipNumber");
        _logger.Collector.GetSnapshot().ShouldAllBe(record => !record.Message.Contains(Chip, StringComparison.Ordinal));
    }
}
