using System.Net;
using System.Text;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Places;

public sealed class NominatimPlaceSearchProviderTests
{
    private const string Contact = "mailto:project@example.org";

    private static (NominatimPlaceSearchProvider Provider, StubHttpMessageHandler Handler) Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        var handler = new StubHttpMessageHandler(respond);
        var client = new HttpClient(handler);
        NominatimPlaceSearchProvider.Configure(client, new GeocodingOptions { Enabled = true, Contact = Contact });
        return (new NominatimPlaceSearchProvider(client), handler);
    }

    private static (NominatimPlaceSearchProvider Provider, StubHttpMessageHandler Handler) Create(HttpStatusCode status, string? json = null) =>
        Create((_, _) => Task.FromResult(StubHttpMessageHandler.Reply(status, json)));

    private static readonly TimeSpan _budget = TimeSpan.FromSeconds(5);

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_SendsOneGetWithTheEncodedQueryAndTheFixedParameters()
    {
        var (provider, handler) = Create(HttpStatusCode.OK, "[]");

        await provider.SearchAsync("Gedimino pr 1 & Vilnius=#?", _budget, CancellationToken.None);

        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ShouldNotBeNull();
        request.Uri.GetLeftPart(UriPartial.Path).ShouldBe("https://nominatim.openstreetmap.org/search");
        request.Uri.Query.ShouldBe("?q=Gedimino%20pr%201%20%26%20Vilnius%3D%23%3F&format=jsonv2&limit=5&accept-language=en");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_SendsTheIdentifyingUserAgent_AndNoRefererCookieOrForwardedAddress()
    {
        var (provider, handler) = Create(HttpStatusCode.OK, "[]");

        await provider.SearchAsync("Vilnius", _budget, CancellationToken.None);

        var headers = handler.Requests.Single().Headers;
        headers["User-Agent"].ShouldMatch(@"^AIAnimalFind/[0-9A-Za-z.\-]+[ ,]\(\+mailto:project@example\.org\)$");
        headers.ContainsKey("Referer").ShouldBeFalse();
        headers.ContainsKey("Cookie").ShouldBeFalse();
        headers.ContainsKey("Authorization").ShouldBeFalse();
        headers.Keys.ShouldNotContain(key => key.StartsWith("X-Forwarded", StringComparison.OrdinalIgnoreCase));
        headers.ContainsKey("Forwarded").ShouldBeFalse();
        headers["Accept"].ShouldBe("application/json");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void UserAgent_UsesTheContactAndDropsBuildMetadataFromTheVersion()
    {
        var agent = NominatimPlaceSearchProvider.UserAgent("https://example.org/contact");

        agent.ShouldEndWith(" (+https://example.org/contact)");
        agent.ShouldStartWith("AIAnimalFind/");
        agent.Split(' ')[0].ShouldNotContain("+", customMessage: "no build metadata (git hash) in the version");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_ParsesUpToFiveSuggestions_With5DecimalsAndAShortName()
    {
        var json = """
            [
              {"lat":"54.685691234","lon":"25.286284999","display_name":"Gedimino prospektas 1, Senamiestis, Vilnius, Lithuania","name":"Gedimino prospektas"},
              {"lat":"54.7","lon":"25.3","display_name":"1, Pylimo gatve, Vilnius","name":""},
              {"lat":"-0.000004","lon":"-179.999996","display_name":"Middle of nowhere","name":"Nowhere"},
              {"lat":"1","lon":"2","display_name":"Four"},
              {"lat":"3","lon":"4","display_name":"Five"},
              {"lat":"5","lon":"6","display_name":"Six is dropped"}
            ]
            """;
        var (provider, _) = Create(HttpStatusCode.OK, json);

        var result = await provider.SearchAsync("gedimino", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Found);
        result.Items.Count.ShouldBe(5);
        result.Items[0].ShouldBe(new PlaceSuggestion("Gedimino prospektas 1, Senamiestis, Vilnius, Lithuania", "Gedimino prospektas", 54.68569, 25.28628));
        result.Items[1].ShortName.ShouldBe(string.Empty, customMessage: "too short for an area name -> empty");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_RoundsHalfAwayFromZeroTo5Decimals()
    {
        var json = """[{"lat":"54.123455","lon":"-25.123455","display_name":"Somewhere nice","name":"Somewhere nice"}]""";
        var (provider, _) = Create(HttpStatusCode.OK, json);

        var item = (await provider.SearchAsync("x y z", _budget, CancellationToken.None)).Items.Single();

        item.Latitude.ShouldBe(54.12346);
        item.Longitude.ShouldBe(-25.12346);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_ShortName_IsStrippedOfControlFormatAndBidiCharacters_AndCutAt100()
    {
        var hostile = "Shelter‮\u0000 ​name\r\nline\t" + new string('x', 200);
        var json = System.Text.Json.JsonSerializer.Serialize(new[] { new { lat = "54.1", lon = "25.1", display_name = hostile + ", Vilnius", name = hostile } });
        var (provider, _) = Create(HttpStatusCode.OK, json);

        var item = (await provider.SearchAsync("shelter", _budget, CancellationToken.None)).Items.Single();

        item.ShortName.Length.ShouldBeLessThanOrEqualTo(100);
        item.ShortName.ShouldStartWith("Shelter name line xxx");
        item.ShortName.ShouldNotContain("‮");
        item.ShortName.ShouldNotContain("\u0000");
        item.ShortName.ShouldNotContain("​");
        item.ShortName.ShouldNotContain("\n");
        item.ShortName.ShouldNotContain("\t");
        item.Label.Length.ShouldBeLessThanOrEqualTo(200);
        item.Label.ShouldNotContain("‮");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S1")]
    [InlineData("""[{"lat":"91","lon":"25","display_name":"x place"}]""")]
    [InlineData("""[{"lat":"54","lon":"181","display_name":"x place"}]""")]
    [InlineData("""[{"lat":"abc","lon":"25","display_name":"x place"}]""")]
    [InlineData("""[{"lat":"NaN","lon":"25","display_name":"x place"}]""")]
    [InlineData("""[{"lon":"25","display_name":"x place"}]""")]
    [InlineData("""[{"lat":null,"lon":"25","display_name":"x place"}]""")]
    [InlineData("""[{"lat":"54","lon":"25"}]""")]
    [InlineData("""[42, "text", null, []]""")]
    public async Task Search_SkipsEntriesWithBadCoordinatesOrNoText(string json)
    {
        var (provider, _) = Create(HttpStatusCode.OK, json);

        var result = await provider.SearchAsync("zzz", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Found);
        result.Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S4")]
    public async Task Search_AnEmptyArray_IsFoundWithNoItems()
    {
        var (provider, _) = Create(HttpStatusCode.OK, "[]");

        var result = await provider.SearchAsync("zzzzqqq nowhere", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Found);
        result.Items.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S5")]
    [InlineData(HttpStatusCode.InternalServerError, "http-500")]
    [InlineData(HttpStatusCode.BadGateway, "http-502")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "http-503")]
    [InlineData(HttpStatusCode.BadRequest, "http-400")]
    [InlineData(HttpStatusCode.Found, "http-302")]
    public async Task Search_OtherFailures_AreUnavailable_WithAFixedReason(HttpStatusCode status, string reason)
    {
        var (provider, _) = Create(status, "[]");

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Unavailable);
        result.Reason.ShouldBe(reason);
        result.Items.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S5")]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Search_403And429_AreRefused_SoTheCallerBacksOff(HttpStatusCode status)
    {
        var (provider, _) = Create(status, "{}");

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Refused);
        result.StatusCode.ShouldBe((int)status);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S5")]
    [InlineData("not json at all")]
    [InlineData("{\"lat\":\"1\"}")]
    [InlineData("\"text\"")]
    [InlineData("")]
    [InlineData("[{\"lat\":")]
    public async Task Search_GarbageOrNonArrayBody_IsUnreadable(string body)
    {
        var (provider, _) = Create(HttpStatusCode.OK, body);

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Unavailable);
        result.Reason.ShouldBe("unreadable");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_ABodyOver64KB_IsRefusedWithoutBeingParsed()
    {
        var padding = new string(' ', NominatimPlaceSearchProvider.MaxResponseBytes + 10);
        var (provider, _) = Create(HttpStatusCode.OK, "[]" + padding);

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Unavailable);
        result.Reason.ShouldBe("oversize");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_ABodyOver64KBWithoutALength_IsStoppedWhileReading()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new EndlessStream()),
        }));

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Reason.ShouldBe("oversize");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_RunningOutOfBudget_IsATimeout()
    {
        var (provider, _) = Create(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var result = await provider.SearchAsync("x y z", TimeSpan.FromMilliseconds(30), CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Unavailable);
        result.Reason.ShouldBe("timeout");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_ABodyCutOffWhileReading_IsUnavailable_NotAnException()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) }));

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Unavailable);
        result.Reason.ShouldBe("network");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_ANetworkError_IsUnavailable()
    {
        var (provider, _) = Create((_, _) => throw new HttpRequestException("boom with secret details"));

        var result = await provider.SearchAsync("x y z", _budget, CancellationToken.None);

        result.Kind.ShouldBe(ProviderOutcomeKind.Unavailable);
        result.Reason.ShouldBe("network");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_WhenTheCallerLeaves_TheCancellationPropagates()
    {
        var (provider, _) = Create(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => provider.SearchAsync("x y z", _budget, cts.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Source_DisablesCookiesAndRedirects_AndAddsNoClientAddressHandler()
    {
        var hosting = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Places", "PlaceSearchHosting.cs"));

        hosting.ShouldContain("UseCookies = false");
        hosting.ShouldContain("AllowAutoRedirect = false");
        hosting.ShouldNotContain("ClientIpForwardingHandler");
    }

    private sealed class BrokenStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("connection reset");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("connection reset");

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)' ', offset, count);
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            buffer.Span.Fill((byte)' ');
            return ValueTask.FromResult(buffer.Length);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
