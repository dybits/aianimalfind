using System.Net;
using System.Text;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

public sealed class MainApiClientTests
{
    private const string ListingJson = """
        {"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat - Antakalnis","type":"Found","species":"Cat","status":"Active","areaText":"Vilnius, Antakalnis",
         "approximateLocation":{"latitude":54.7233,"longitude":25.3327,"radiusMetres":500},"occurredOn":"2026-10-14","description":"Friendly","hasChip":true,"sightingOnly":false,
         "photos":[{"id":"a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47","position":0}],"contactShared":{"email":false,"phone":false},
         "createdAt":"2026-10-14T12:00:00+00:00","updatedAt":"2026-10-14T12:00:00+00:00","viewer":{"isAuthor":false,"isStaff":false}}
        """;

    private const string AccessToken = "AT-secret-token-value";

    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    private static MainApiOptions Options(TimeSpan? timeout = null, TimeSpan? uploadTimeout = null) => new()
    {
        BaseUrl = "https://main.test/",
        Timeout = timeout ?? TimeSpan.FromSeconds(10),
        UploadTimeout = uploadTimeout ?? TimeSpan.FromSeconds(90),
    };

    private MainApiClient Create(StubHttpMessageHandler handler, string? token = AccessToken, MainApiOptions? options = null)
    {
        options ??= Options();
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);
    }

    private static NewListingRequest Request(int photos = 2, string? field = null)
    {
        var fields = new Dictionary<string, string> { ["type"] = "Found", ["species"] = "Cat", ["areaText"] = "Vilnius, Antakalnis" };
        if (field is not null)
        {
            fields[field] = "x";
        }

        return new NewListingRequest(fields, [.. Enumerable.Range(0, photos).Select(i => new PhotoFile(() => new MemoryStream(Encoding.ASCII.GetBytes($"JPEGDATA{i}")), 9))]);
    }

    private static string Problem(string type, string? errors = null, string traceId = "00-abc") =>
        $$"""{"type":"{{type}}","title":"x","status":400{{(errors is null ? string.Empty : ",\"errors\":" + errors)}},"traceId":"{{traceId}}"}""";

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void Configure_SetsBaseAddressNoClientTimeoutAndTwoHundredFiftySixKilobyteCap()
    {
        using var http = new HttpClient();

        MainApiClient.Configure(http, Options());

        http.BaseAddress.ShouldBe(new Uri("https://main.test/"));
        http.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
        http.MaxResponseContentBufferSize.ShouldBe(256 * 1024);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task CreateListing_Created_SendsMultipartWithTheExactFieldNamesAndThePhotosAsStreamedFileParts()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, ListingJson);

        var result = await Create(handler).CreateListingAsync(Request(photos: 2), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Id.ShouldBe(Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10"));
        result.Value.Photos.ShouldHaveSingleItem().Position.ShouldBe(0);
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri("https://main.test/api/listings"));
        var body = request.Body.ShouldNotBeNull();
        body.ShouldContain("name=type");
        body.ShouldContain("name=species");
        body.ShouldContain("name=areaText");
        body.ShouldContain("Found");
        body.ShouldContain("name=photos");
        body.ShouldContain("JPEGDATA0");
        body.ShouldContain("JPEGDATA1");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S6")]
    public async Task CreateListing_NeverSendsTheOriginalFileNames()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, ListingJson);
        var request = new NewListingRequest(
            new Dictionary<string, string> { ["type"] = "Found" },
            [new PhotoFile(() => new MemoryStream([1, 2, 3]), 3)]);

        await Create(handler).CreateListingAsync(request, TestContext.Current.CancellationToken);

        var body = handler.Requests.Single().Body!;
        body.ShouldContain("filename=photo-1");
        body.ShouldNotContain(".jpg", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task CreateListing_SendsTheBearerTokenOnlyWhenSignedIn()
    {
        var signedIn = StubHttpMessageHandler.Responding(HttpStatusCode.Created, ListingJson);
        await Create(signedIn).CreateListingAsync(Request(0), TestContext.Current.CancellationToken);

        signedIn.Requests.Single().Authorization.ShouldBe($"Bearer {AccessToken}");
        signedIn.Requests.Single().Headers.ShouldNotContainKey("Cookie");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task CreateListing_NobodySignedIn_IsASessionEndWithoutAnyRequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Created, ListingJson);

        var result = await Create(handler, token: null).CreateListingAsync(Request(0), TestContext.Current.CancellationToken);

        result.Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public async Task GetListing_ReadsTheAuthorOnlyRetentionBlock_AndItsAbsenceForEveryoneElse()
    {
        var withBlock = ListingJson.Replace("\"viewer\":", "\"retention\":{\"deleteOn\":\"2027-06-02\",\"noticeSent\":true},\"viewer\":", StringComparison.Ordinal);
        var id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

        var author = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, withBlock)).GetListingAsync(id, TestContext.Current.CancellationToken);
        var visitor = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson), token: null).GetListingAsync(id, TestContext.Current.CancellationToken);

        author.Value.Retention.ShouldBe(new RetentionWire(new DateOnly(2027, 6, 2), true));
        visitor.Value.Retention.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task GetListing_Visitor_SendsNoAuthorization()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson);
        var id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

        var result = await Create(handler, token: null).GetListingAsync(id, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.HasChip.ShouldBeTrue();
        result.Value.ApproximateLocation.ShouldBe(new ApproximateLocationWire(54.7233, 25.3327, 500));
        result.Value.ExactLocation.ShouldBeNull();
        var request = handler.Requests.ShouldHaveSingleItem();
        request.Uri.ShouldBe(new Uri($"https://main.test/api/listings/{id:D}"));
        request.Authorization.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task GetListing_SignedIn_SendsTheBearerTokenSoMainCanRecogniseTheAuthor()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, ListingJson);

        await Create(handler).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        handler.Requests.Single().Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task GetMyListings_AsksForThePageAndParsesTheItems()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """
            {"items":[{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","title":"Found cat - Antakalnis","type":"Found","species":"Cat","status":"Closed","areaText":"Vilnius","occurredOn":"2026-10-14","closeReason":"Reunited","createdAt":"2026-10-14T12:00:00+00:00"}],"page":2,"pageSize":20,"total":21}
            """);

        var result = await Create(handler).GetMyListingsAsync(2, 20, TestContext.Current.CancellationToken);

        handler.Requests.Single().Uri.ShouldBe(new Uri("https://main.test/api/my/listings?page=2&pageSize=20"));
        result.Value.Total.ShouldBe(21);
        result.Value.Items.ShouldHaveSingleItem().CloseReason.ShouldBe("Reunited");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task GetMyListings_NobodySignedIn_IsASessionEndWithoutARequest()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");

        var result = await Create(handler, token: null).GetMyListingsAsync(1, 20, TestContext.Current.CancellationToken);

        result.Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task Failure400_KeepsOnlyWellFormedFieldNamesAndCodes()
    {
        var errors = """{"occurredOn":["occurredOn.in-future"],"photos[1]":["photo.unsupported-type"],"bad field!":["x.y"],"areaText":["Free text from the server."],"description":["description.too-long"]}""";
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, Problem("https://tools.ietf.org/html/rfc9110#section-15.5.1", errors));

        var result = await Create(handler).CreateListingAsync(Request(0), TestContext.Current.CancellationToken);

        var failure = result.Failure;
        failure.StatusCode.ShouldBe(400);
        failure.Code.ShouldBeNull();
        failure.FieldErrors.Keys.ShouldBe(["occurredOn", "photos[1]", "description"], ignoreOrder: true);
        failure.FieldErrors["occurredOn"].ShouldBe(["occurredOn.in-future"]);
        failure.TraceId.ShouldBe("00-abc");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S7")]
    [Trait("AC", "FEAT-005/US-8/S1")]
    [InlineData(HttpStatusCode.Conflict, "https://aianimalfind.dev/problems/active-listing-limit", "active-listing-limit")]
    [InlineData(HttpStatusCode.Conflict, "https://aianimalfind.dev/problems/try-again", "try-again")]
    [InlineData(HttpStatusCode.Gone, "https://aianimalfind.dev/problems/listing-closed", "listing-closed")]
    [InlineData(HttpStatusCode.NotFound, "https://tools.ietf.org/html/rfc9110#section-15.5.5", null)]
    [InlineData(HttpStatusCode.Forbidden, "https://tools.ietf.org/html/rfc9110#section-15.5.4", null)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "https://tools.ietf.org/html/rfc9110#section-15.5.14", null)]
    [InlineData(HttpStatusCode.UnsupportedMediaType, "https://tools.ietf.org/html/rfc9110#section-15.5.16", null)]
    [InlineData(HttpStatusCode.Unauthorized, "https://tools.ietf.org/html/rfc9110#section-15.5.2", null)]
    public async Task OrdinaryFailures_KeepTheStatusAndTheStableCode(HttpStatusCode status, string type, string? code)
    {
        var handler = StubHttpMessageHandler.Responding(status, Problem(type));

        var failure = (await Create(handler).CreateListingAsync(Request(0), TestContext.Current.CancellationToken)).Failure;

        failure.StatusCode.ShouldBe((int)status);
        failure.Code.ShouldBe(code);
        failure.IsUnavailable.ShouldBeFalse();
        _logger.Collector.Count.ShouldBe(0, "expected refusals are not logged");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Failure401_IsASessionEndAnd403IsForbidden()
    {
        var unauthorized = (await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized)).CreateListingAsync(Request(0), TestContext.Current.CancellationToken)).Failure;
        var forbidden = (await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Forbidden)).CreateListingAsync(Request(0), TestContext.Current.CancellationToken)).Failure;

        unauthorized.IsSessionEnded.ShouldBeTrue();
        unauthorized.IsForbidden.ShouldBeFalse();
        forbidden.IsForbidden.ShouldBeTrue();
        forbidden.IsSessionEnded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task Failure429_ReadsRetryAfterFromTheHeader()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem("https://aianimalfind.dev/problems/daily-listing-limit"), retryAfter: "14400");

        var failure = (await Create(handler).CreateListingAsync(Request(0), TestContext.Current.CancellationToken)).Failure;

        failure.StatusCode.ShouldBe(429);
        failure.Code.ShouldBe("daily-listing-limit");
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(14400));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("99999999")]
    public async Task Failure429_AnUnusableRetryAfter_IsIgnored(string header)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem("https://tools.ietf.org/html/rfc6585#section-4"), retryAfter: header);

        (await Create(handler).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure.RetryAfter.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Failure503WithAStableCode_IsAnOrdinaryNamedFailure_AndAuthKeysOutageIsRecognised()
    {
        var store = StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, Problem("https://aianimalfind.dev/problems/photo-store-unavailable"), retryAfter: "30");
        var keys = StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, Problem("https://aianimalfind.dev/problems/auth-keys-unavailable"), retryAfter: "30");

        var storeFailure = (await Create(store).CreateListingAsync(Request(0), TestContext.Current.CancellationToken)).Failure;
        var keysFailure = (await Create(keys).GetMyListingsAsync(1, 20, TestContext.Current.CancellationToken)).Failure;

        storeFailure.IsUnavailable.ShouldBeFalse();
        storeFailure.Code.ShouldBe("photo-store-unavailable");
        storeFailure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        keysFailure.IsAuthOutage.ShouldBeTrue();
        keysFailure.IsSessionEnded.ShouldBeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Failure5xxWithoutAStableCode_IsAnOutageAndIsLogged(HttpStatusCode status)
    {
        var handler = StubHttpMessageHandler.Responding(status, """{"type":"https://tools.ietf.org/html/rfc9110#section-15.6.1","title":"x","status":500,"traceId":"00-xyz"}""");

        var failure = (await Create(handler).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure;

        failure.IsUnavailable.ShouldBeTrue();
        failure.Reason.ShouldBe(MainUnavailableReason.ServerError);
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7402).Message.ShouldContain("server-error");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task ConnectionFailure_IsUnavailableAndTheLogHasTheExceptionTypeOnly()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("connection refused to 10.1.2.3"));

        var failure = (await Create(handler).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure;

        failure.Reason.ShouldBe(MainUnavailableReason.ConnectionFailed);
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7402);
        record.Message.ShouldContain("HttpRequestException");
        record.Message.ShouldNotContain("10.1.2.3");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Timeout_IsUnavailable_AndTheCallersCancellationIsNot()
    {
        var hanging = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        // The validator allows 2 seconds at the least; the client itself honours any value, so use a very short one directly.
        var quick = Create(hanging, options: Options(timeout: TimeSpan.FromMilliseconds(50)));
        var client = Create(hanging, options: Options(timeout: TimeSpan.FromSeconds(30)));

        var failure = (await quick.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure;

        failure.Reason.ShouldBe(MainUnavailableReason.Timeout);

        using var cancellation = new CancellationTokenSource();
        var pending = client.GetListingAsync(Guid.NewGuid(), cancellation.Token);
        await cancellation.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task UploadsUseTheUploadTimeoutAndOtherCallsTheOrdinaryOne()
    {
        var hanging = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = Create(hanging, options: Options(timeout: TimeSpan.FromMilliseconds(30), uploadTimeout: TimeSpan.FromMilliseconds(600)));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await client.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        var ordinary = clock.Elapsed;
        clock.Restart();
        await client.CreateListingAsync(Request(0), TestContext.Current.CancellationToken);
        var upload = clock.Elapsed;

        ordinary.ShouldBeLessThan(TimeSpan.FromMilliseconds(500));
        upload.ShouldBeGreaterThan(ordinary);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task EveryCallIsExactlyOneRequest_NothingIsRetried()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError);
        var client = Create(handler);

        await client.CreateListingAsync(Request(1), TestContext.Current.CancellationToken);
        await client.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task SuccessWithAnUnreadableBody_IsUnavailable()
    {
        var notJson = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "this is not json {");
        var empty = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "null");

        (await Create(notJson).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure.Reason.ShouldBe(MainUnavailableReason.InvalidResponse);
        (await Create(empty).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure.Reason.ShouldBe(MainUnavailableReason.InvalidResponse);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task AnAnswerOverTheCap_IsUnavailable()
    {
        var huge = "{\"title\":\"" + new string('x', 300 * 1024) + "\"}";
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, huge);

        (await Create(handler).GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Failure.IsUnavailable.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task ProblemText_TitleDetailAndForeignTypes_NeverReachTheFailure()
    {
        var handler = StubHttpMessageHandler.Responding(
            HttpStatusCode.BadRequest,
            """{"type":"https://evil.example/problems/inject","title":"<script>alert(1)</script>","detail":"Server says: secret text","status":400,"traceId":"bad id with spaces!"}""");

        var failure = (await Create(handler).CreateListingAsync(Request(0), TestContext.Current.CancellationToken)).Failure;

        failure.Code.ShouldBeNull();
        failure.TraceId.ShouldBeNull();
        failure.FieldErrors.ShouldBeEmpty();
        failure.ToString().ShouldNotContain("secret text");
    }

    [Theory]
    [InlineData("https://aianimalfind.dev/problems/daily-listing-limit", "daily-listing-limit")]
    [InlineData("https://aianimalfind.dev/problems/UPPER", null)]
    [InlineData("https://aianimalfind.dev/problems/a/b", null)]
    [InlineData("https://aianimalfind.dev/problems/", null)]
    [InlineData("https://other.example/problems/try-again", null)]
    [InlineData(null, null)]
    public void CodeOf_AcceptsOnlyTheStableCodesOfMainsOwnTypes(string? type, string? expected)
    {
        MainApiClient.CodeOf(type).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_Ok_ReturnsTheStreamAndOnlyThePassableHeaders()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            response.Headers.TryAddWithoutValidation("Cache-Control", "private, max-age=300");
            response.Headers.TryAddWithoutValidation("Set-Cookie", "x=y");
            return Task.FromResult(response);
        });
        var listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
        var photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

        using var result = await Create(handler).GetPhotoAsync(listing, photo, "thumb", TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.ContentType.ShouldBe("image/jpeg");
        result.ContentLength.ShouldBe(4);
        result.CacheControl.ShouldBe("max-age=300, private");
        handler.Requests.Single().Uri.ShouldBe(new Uri($"https://main.test/api/listings/{listing:D}/photos/{photo:D}?size=thumb"));
        using var copy = new MemoryStream();
        await result.Content!.CopyToAsync(copy, TestContext.Current.CancellationToken);
        copy.ToArray().ShouldBe([(byte)1, (byte)2, (byte)3, (byte)4]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task GetPhoto_Refusals_KeepOnlyTheStatusAndTheWait(HttpStatusCode status)
    {
        var handler = StubHttpMessageHandler.Responding(status, retryAfter: status == HttpStatusCode.TooManyRequests ? "12" : null);

        using var result = await Create(handler).GetPhotoAsync(Guid.NewGuid(), Guid.NewGuid(), "full", TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe((int)status);
        result.RetryAfter.ShouldBe(status == HttpStatusCode.TooManyRequests ? TimeSpan.FromSeconds(12) : null);
        result.Content.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_ServerErrorAndNoConnection_AreNoAnswerAndAreLogged()
    {
        using var serverError = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError)).GetPhotoAsync(Guid.NewGuid(), Guid.NewGuid(), "full", TestContext.Current.CancellationToken);
        using var noConnection = await Create(new StubHttpMessageHandler((_, _) => throw new HttpRequestException("x"))).GetPhotoAsync(Guid.NewGuid(), Guid.NewGuid(), "full", TestContext.Current.CancellationToken);

        serverError.Unavailable.ShouldBe(MainUnavailableReason.ServerError);
        noConnection.Unavailable.ShouldBe(MainUnavailableReason.ConnectionFailed);
        _logger.Collector.GetSnapshot().Count(r => r.Id.Id == 7402).ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_SendsTheTokenOnlyWhenSignedIn()
    {
        var visitor = StubHttpMessageHandler.Responding(HttpStatusCode.NotFound);
        var author = StubHttpMessageHandler.Responding(HttpStatusCode.NotFound);

        using var a = await Create(visitor, token: null).GetPhotoAsync(Guid.NewGuid(), Guid.NewGuid(), "full", TestContext.Current.CancellationToken);
        using var b = await Create(author).GetPhotoAsync(Guid.NewGuid(), Guid.NewGuid(), "full", TestContext.Current.CancellationToken);

        visitor.Requests.Single().Authorization.ShouldBeNull();
        author.Requests.Single().Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public async Task NothingSecretOrPersonalReachesTheLog()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, Problem("https://aianimalfind.dev/problems/x", traceId: "00-trace"));
        var client = Create(handler);

        await client.CreateListingAsync(Request(1), TestContext.Current.CancellationToken);
        await client.GetListingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        foreach (var record in _logger.Collector.GetSnapshot())
        {
            var text = record.Message + string.Join(' ', record.StructuredState ?? []);
            text.ShouldNotContain(AccessToken);
            text.ShouldNotContain("JPEGDATA");
            text.ShouldNotContain("Antakalnis");
            text.ShouldNotContain("Bearer");
        }
    }

    [Fact]
    public void WireModels_PrintNothing()
    {
        new ListingDetailsWire { Title = "x" }.ToString().ShouldBe("[redacted]");
        new ExactLocationWire(54.1, 25.1).ToString().ShouldBe("[redacted]");
    }

    [Fact]
    public async Task NullRequest_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK)).CreateListingAsync(null!, TestContext.Current.CancellationToken));
    }
}
