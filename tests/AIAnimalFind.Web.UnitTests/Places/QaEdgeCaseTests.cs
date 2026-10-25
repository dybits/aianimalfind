using System.Diagnostics.Metrics;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Places;

/// <summary>QA edge cases for FEAT-008 PR 1 (US-1, US-2): query bounds, cache key, the 1 request per second gate under load, back-off, coordinates, headers.</summary>
public sealed class QaEdgeCaseTests : IDisposable
{
    private const string Caller = "sub:3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10";
    private static readonly PlaceSuggestion _vilnius = new("Vilnius, Lithuania", "Vilnius", 54.68716, 25.27971);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IPlaceSearchProvider> _provider = new();
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly GeocodingOptions _options = new() { Enabled = true, Contact = "mailto:project@example.org", MinInterval = TimeSpan.FromSeconds(1) };
    private readonly PlaceSearchMetrics _metrics;
    private readonly GeocodeGate _gate;

    public QaEdgeCaseTests()
    {
        _metrics = new PlaceSearchMetrics(_services.GetRequiredService<IMeterFactory>());
        _gate = new GeocodeGate(_time, Options.Create(_options));
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
    }

    public void Dispose()
    {
        _gate.Dispose();
        _metrics.Dispose();
        _services.Dispose();
    }

    private PlaceSearchService Service() => new(_provider.Object, _gate, Options.Create(_options), _time, _metrics, new FakeLogger<PlaceSearchService>());

    private void ProviderWasCalled(Times times) =>
        _provider.Verify(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), times);

    /// <summary>Runs the fake clock forward in small steps until every task is done (or the limit is hit).</summary>
    private async Task DriveAsync(IEnumerable<Task> tasks, int steps = 120)
    {
        var all = tasks.ToArray();
        for (var i = 0; i < steps && !all.All(t => t.IsCompleted); i++)
        {
            for (var y = 0; y < 30; y++)
            {
                await Task.Yield();
            }

            _time.Advance(TimeSpan.FromMilliseconds(100));
        }

        await Task.WhenAll(all);
    }

    // ---- query length, unsafe characters, unicode -------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData("Žemaitijos g. 5, Kaunas")]
    [InlineData("Åre, Sverige")]
    [InlineData("東京駅")]
    [InlineData("<b>Vilnius</b>")]
    [InlineData("O'Connell St & Co; \"x\"")]
    [InlineData("Vilnius\u00A0Antakalnis")]
    public async Task Search_UnicodeAndMarkupLookingText_IsJustText_AndIsAccepted(string query)
    {
        var result = await Service().SearchAsync(query, Caller, CancellationToken.None);

        result.Status.ShouldBe(PlaceSearchStatus.Found);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData("\u00ADabc def")]
    [InlineData("abc\u200Ddef")]
    [InlineData("abc\uFEFFdef")]
    [InlineData("abc\u007Fdef")]
    [InlineData("abc\u0085def")]
    [InlineData("abc\r\ndef")]
    [InlineData("abc\0def")]
    public async Task Search_MoreUnsafeCharacters_AreRefusedWithoutARequest(string query)
    {
        var result = await Service().SearchAsync(query, Caller, CancellationToken.None);

        result.Status.ShouldBe(PlaceSearchStatus.Invalid);
        ProviderWasCalled(Times.Never());
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData("a\u2003\u2003b", true)]
    [InlineData("a      b", true)]
    [InlineData("a\u2028b", true)]
    [InlineData(" \t \u2003 ", false)]
    public void Normalise_InnerWhiteSpaceIsCollapsed_AndWhiteSpaceOnlyIsTooShort(string query, bool accepted)
    {
        var result = PlaceSearchService.Normalise(query, out var problem);

        (result is not null).ShouldBe(accepted);
        if (accepted)
        {
            result.ShouldBe("a b");
        }
        else
        {
            problem.ShouldBe(PlaceQueryProblem.TooShort);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public void Normalise_TheLimitIsTested_BeforeCollapsing_SoAHundredAndOneWithDoubleSpacesIsRefused()
    {
        var text = new string('a', 50) + "  " + new string('b', 49);

        PlaceSearchService.Normalise(text, out var problem).ShouldBeNull();
        problem.ShouldBe(PlaceQueryProblem.TooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public void Normalise_AnEmoji_CountsAsTwoCharacters_SoOnePictogramIsTooShortAndTwoAreFine()
    {
        PlaceSearchService.Normalise("\U0001F415", out var problem).ShouldBeNull();
        problem.ShouldBe(PlaceQueryProblem.TooShort);

        PlaceSearchService.Normalise("\U0001F415\U0001F415", out _).ShouldNotBeNull();
    }

    // ---- cache key --------------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S1")]
    [InlineData("ŽEMAITIJA", "žemaitija")]
    [InlineData("  Gedimino   PR  1 ", "gedimino pr 1")]
    [InlineData("Gedimino\tpr\u00A01", "GEDIMINO PR 1")]
    public async Task Search_TheSamePlaceWrittenDifferently_IsOneCacheEntry(string first, string second)
    {
        var service = Service();

        await service.SearchAsync(first, Caller, CancellationToken.None);
        await service.SearchAsync(second, Caller, CancellationToken.None);

        ProviderWasCalled(Times.Once());
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_DifferentTexts_AreDifferentCacheEntries()
    {
        var service = Service();
        await service.SearchAsync("Vilnius 1", Caller, CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(1));
        await service.SearchAsync("Vilnius 2", Caller, CancellationToken.None);

        ProviderWasCalled(Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_ACachedAnswer_IsSharedBetweenPeople()
    {
        var service = Service();

        await service.SearchAsync("shared query", "sub:a", CancellationToken.None);
        var other = await service.SearchAsync("shared query", "sub:b", CancellationToken.None);

        other.Status.ShouldBe(PlaceSearchStatus.Found);
        ProviderWasCalled(Times.Once());
    }

    // ---- the 1 request per second gate under concurrency ------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Gate_FourCallersAtOnce_AreServedOneByOne_AtLeastOneSecondApart()
    {
        var starts = new List<DateTimeOffset>();
        var inside = 0;
        var maxInside = 0;

        async Task CallerAsync()
        {
            using var lease = await _gate.EnterAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            lease.ShouldNotBeNull();
            maxInside = Math.Max(maxInside, Interlocked.Increment(ref inside));
            lock (starts)
            {
                starts.Add(_time.GetUtcNow());
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300), _time);
            Interlocked.Decrement(ref inside);
        }

        await DriveAsync(Enumerable.Range(0, 4).Select(_ => CallerAsync()).ToArray(), 300);

        maxInside.ShouldBe(1);
        starts.Count.ShouldBe(4);
        var ordered = starts.Order().ToArray();
        for (var i = 1; i < ordered.Length; i++)
        {
            (ordered[i] - ordered[i - 1]).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(1300), "300 ms of work plus the 1 s spacing");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Service_TenDifferentSearchesAtOnce_NeverRunTogether_AndTheSurplusIsToldUnavailable()
    {
        var inFlight = 0;
        var maxInFlight = 0;
        var times = new List<DateTimeOffset>();
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                maxInFlight = Math.Max(maxInFlight, Interlocked.Increment(ref inFlight));
                lock (times)
                {
                    times.Add(_time.GetUtcNow());
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), _time);
                Interlocked.Decrement(ref inFlight);
                return ProviderResult.Found([_vilnius]);
            });
        var service = Service();

        var searches = Enumerable.Range(0, 10).Select(i => service.SearchAsync($"query number {i}", $"sub:{i}", CancellationToken.None)).ToArray();
        await DriveAsync(searches, 300);
        var results = await Task.WhenAll(searches);

        maxInFlight.ShouldBe(1);
        results.Count(r => r.Status == PlaceSearchStatus.Found).ShouldBe(times.Count);
        results.Count(r => r.Status == PlaceSearchStatus.Unavailable).ShouldBe(10 - times.Count);
        times.Count.ShouldBeInRange(1, 5, "one holder and at most four waiters get a turn, the rest are refused at once");
        var ordered = times.Order().ToArray();
        for (var i = 1; i < ordered.Length; i++)
        {
            (ordered[i] - ordered[i - 1]).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1));
        }
    }

    // ---- back-off ---------------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData(403)]
    [InlineData(429)]
    public async Task Search_AnUpstreamRefusal_StopsEveryoneForFiveMinutes(int status)
    {
        _provider.SetupSequence(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Refused(status))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
        var service = Service();

        (await service.SearchAsync("first query", "sub:a", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Unavailable);
        _time.Advance(TimeSpan.FromMinutes(4));
        (await service.SearchAsync("other query", "sub:b", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Unavailable);

        ProviderWasCalled(Times.Once());
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("timeout")]
    [InlineData("http-500")]
    [InlineData("network")]
    public async Task Search_OrdinaryFailures_DoNotStartABackOff_AndAreNotCached(string reason)
    {
        _provider.SetupSequence(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Unavailable(reason))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
        var service = Service();

        (await service.SearchAsync("same query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Unavailable);
        _time.Advance(TimeSpan.FromSeconds(1));
        (await service.SearchAsync("same query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);

        ProviderWasCalled(Times.Exactly(2));
    }

    // ---- kill switches ----------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_SwitchedOff_NeverTouchesTheProvider_WhateverTheText()
    {
        _options.Enabled = false;

        foreach (var query in new[] { "Vilnius", "ab", null, new string('x', 500) })
        {
            (await Service().SearchAsync(query, Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Disabled);
        }

        ProviderWasCalled(Times.Never());
        Service().Enabled.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void GeocodingOptions_EnabledWithoutContact_FailsValidation_NamingTheKey()
    {
        var result = new GeocodingOptionsValidator().Validate(null, new GeocodingOptions { Enabled = true, Contact = null });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Geocoding:Contact");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void GeocodingOptions_DisabledWithoutContact_IsFine()
    {
        new GeocodingOptionsValidator().Validate(null, new GeocodingOptions { Enabled = false, Contact = null }).Failed.ShouldBeFalse();
    }

    // ---- coordinates ------------------------------------------------------------------------------------------------------------------

    private string? FirstCoordinateError(string? latitude, string? longitude, string area = "Vilnius, Antakalnis")
    {
        var errors = new ListingInputValidator(_time).Validate(
            new ListingFormInput
            {
                Type = "Lost",
                Species = "Cat",
                OccurredOn = "2026-10-25",
                AreaText = area,
                Latitude = latitude,
                Longitude = longitude,
                RadiusMetres = "500",
            },
            []);
        return errors.First("latitude") ?? errors.First("longitude");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S6")]
    [InlineData("91", "25")]
    [InlineData("54", "181")]
    [InlineData("-90.00001", "25")]
    [InlineData("54", "-180.00001")]
    [InlineData("Infinity", "25")]
    [InlineData("54", "-Infinity")]
    [InlineData("1e999", "25")]
    [InlineData("54", "0x10")]
    [InlineData("54", "25;DROP")]
    [InlineData("   ", "25")]
    [InlineData("54", null)]
    [InlineData(null, null)]
    public void Validate_BadPoints_GiveTheStoryTextNextToTheField(string? latitude, string? longitude)
    {
        FirstCoordinateError(latitude, longitude).ShouldBe("Choose a place on the map or enter valid coordinates");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S6")]
    [InlineData("0", "0")]
    [InlineData("-0", "-0")]
    [InlineData("90", "-180")]
    [InlineData(" 54.68716 ", " 25.27971 ")]
    [InlineData("+54.5", "25")]
    public void Validate_EdgePointsThatAreValid_AreAccepted(string latitude, string longitude)
    {
        FirstCoordinateError(latitude, longitude).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S1")]
    [InlineData("54.68716;25.27971;Vilnius", true)]
    [InlineData("91;25;Vilnius", false)]
    [InlineData("54;181;Vilnius", false)]
    [InlineData("NaN;25;Vilnius", false)]
    [InlineData("54;Infinity;Vilnius", false)]
    [InlineData("54;25", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData(";;", false)]
    public void TryParseChoice_OnlyAPointInRange_IsUsed(string? choice, bool accepted)
    {
        PlaceFormActions.TryParseChoice(choice, out _, out _, out _).ShouldBe(accepted);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public void TryParseChoice_RoundsTo5Decimals_AndNeverReturnsNegativeZero()
    {
        PlaceFormActions.TryParseChoice("54.1234567;-0.000001;Vilnius", out var latitude, out var longitude, out _).ShouldBeTrue();

        latitude.ShouldBe(54.12346);
        double.IsNegative(longitude).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S1")]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Validate_AreaName_IsThreeToHundredCharacters(int length, bool valid)
    {
        var errors = new ListingInputValidator(_time).Validate(
            new ListingFormInput
            {
                Type = "Lost",
                Species = "Cat",
                OccurredOn = "2026-10-25",
                AreaText = new string('a', length),
                Latitude = "54.7",
                Longitude = "25.3",
                RadiusMetres = "500",
            },
            []);

        (errors.First("areaText") is null).ShouldBe(valid);
    }

    // ---- CSP and Leaflet only on the map pages ----------------------------------------------------------------------------------------

    private static async Task<IHeaderDictionary> HeadersAsync(string path)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        var google = Options.Create(new GoogleOptions { Enabled = false });
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = path;
        var response = RecordingResponseFeature.Install(context);
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask, environment.Object, google, Options.Create(new MapOptions()));

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context.Response.Headers;
    }

    [Theory]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/listings")]
    [InlineData("/listings/")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10")]
    [InlineData("/listings/mine")]
    [InlineData("/listings/new/")]
    [InlineData("/listings/new/extra")]
    [InlineData("/listings/newer")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit/")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/editor")]
    [InlineData("/listings/{5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10}/edit")]
    [InlineData("/x/listings/new")]
    [InlineData("/places/search")]
    [InlineData("/admin")]
    [InlineData("/lib/leaflet/leaflet.js")]
    public async Task TheTileOrigin_IsNeverGrantedOutsideThePublishAndEditPages(string path)
    {
        var headers = await HeadersAsync(path);

        headers.ContentSecurityPolicy.ToString().ShouldNotContain("openstreetmap");
        headers["Referrer-Policy"].ToString().ShouldBe("same-origin");
        ListingPaths.UsesMap(path).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void TheEndpointPath_IsNotAMapPage_AndNeedsNoLocationProfile()
    {
        ListingPaths.UsesLocationProfile("/places/search").ShouldBeFalse();
        ListingPaths.IsUploadPath("/places/search").ShouldBeFalse();
    }
}
