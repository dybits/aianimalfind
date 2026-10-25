using System.Diagnostics.Metrics;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Places;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Places;

public sealed class PlaceSearchServiceTests : IDisposable
{
    private const string Caller = "sub:3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10";

    private static readonly PlaceSuggestion _vilnius = new("Vilnius, Lithuania", "Vilnius", 54.68716, 25.27971);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IPlaceSearchProvider> _provider = new();
    private readonly FakeLogger<PlaceSearchService> _logger = new();
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly GeocodingOptions _options = new() { Enabled = true, Contact = "mailto:project@example.org", MinInterval = TimeSpan.Zero };
    private readonly PlaceSearchMetrics _metrics;
    private readonly GeocodeGate _gate;
    private readonly MetricCollector<long> _requests;

    public PlaceSearchServiceTests()
    {
        _metrics = new PlaceSearchMetrics(_services.GetRequiredService<IMeterFactory>());
        _gate = new GeocodeGate(_time, Options.Create(_options));
        _requests = new MetricCollector<long>(_metrics.Requests);
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
    }

    public void Dispose()
    {
        _gate.Dispose();
        _metrics.Dispose();
        _services.Dispose();
    }

    private PlaceSearchService Service() => new(_provider.Object, _gate, Options.Create(_options), _time, _metrics, _logger);

    private string[] Outcomes() => [.. _requests.GetMeasurementSnapshot().Select(m => (string)m.Tags["outcome"]!)];

    private void ProviderWasCalled(Times times) =>
        _provider.Verify(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), times);

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("ab", false)]
    [InlineData("  ab  ", false)]
    [InlineData("a b", true)]
    [InlineData("abc", true)]
    [InlineData("  abc  ", true)]
    public async Task Search_TheShortBound_IsThreeCharactersAfterTrimming(string? query, bool accepted)
    {
        var result = await Service().SearchAsync(query, Caller, CancellationToken.None);

        if (accepted)
        {
            result.Status.ShouldBe(PlaceSearchStatus.Found);
        }
        else
        {
            result.Status.ShouldBe(PlaceSearchStatus.Invalid);
            result.Problem.ShouldBe(PlaceQueryProblem.TooShort);
            ProviderWasCalled(Times.Never());
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public async Task Search_TheLongBound_Is100CharactersAfterTrimming()
    {
        var service = Service();

        (await service.SearchAsync(new string('a', 100), Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        (await service.SearchAsync(" " + new string('b', 100) + " ", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);

        var tooLong = await service.SearchAsync(new string('c', 101), Caller, CancellationToken.None);
        tooLong.Status.ShouldBe(PlaceSearchStatus.Invalid);
        tooLong.Problem.ShouldBe(PlaceQueryProblem.TooLong);
        ProviderWasCalled(Times.Exactly(2));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData(0x202E)]
    [InlineData(0x200B)]
    [InlineData(0x0000)]
    [InlineData(0x0001)]
    [InlineData(0x000A)]
    [InlineData(0x0009)]
    [InlineData(0x2066)]
    public async Task Search_BidiControlAndFormatCharacters_AreRefusedBeforeAnyRequest(int codePoint)
    {
        var query = "Gedimino" + char.ConvertFromUtf32(codePoint) + "pr 1";

        var result = await Service().SearchAsync(query, Caller, CancellationToken.None);

        result.Status.ShouldBe(PlaceSearchStatus.Invalid);
        result.Problem.ShouldBe(PlaceQueryProblem.UnsafeCharacters);
        ProviderWasCalled(Times.Never());
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public async Task Search_ALoneSurrogate_IsRefusedBeforeAnyRequest()
    {
        var query = "Gedimino" + char.ConvertFromUtf32(0x1F600)[0] + "pr";

        var result = await Service().SearchAsync(query, Caller, CancellationToken.None);

        result.Problem.ShouldBe(PlaceQueryProblem.UnsafeCharacters);
        ProviderWasCalled(Times.Never());
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public async Task Search_AnInvalidText_IsCountedAsInvalid_AndDoesNotUseUpTheRateLimit()
    {
        _options.PerCallerLimit = 1;
        var service = Service();

        await service.SearchAsync("ab", Caller, CancellationToken.None);
        await service.SearchAsync("ab", Caller, CancellationToken.None);
        var ok = await service.SearchAsync("Vilnius", Caller, CancellationToken.None);

        ok.Status.ShouldBe(PlaceSearchStatus.Found);
        Outcomes().ShouldBe(["invalid", "invalid", "upstream-ok"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_WhenSwitchedOff_AnswersDisabledWithoutLookingAtTheText()
    {
        _options.Enabled = false;

        var result = await Service().SearchAsync("ab", Caller, CancellationToken.None);

        result.Status.ShouldBe(PlaceSearchStatus.Disabled);
        ProviderWasCalled(Times.Never());
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_SendsTheTrimmedTextWithCollapsedWhiteSpace_AndReturnsTheSuggestions()
    {
        var result = await Service().SearchAsync("  Gedimino   pr   1  Vilnius ", Caller, CancellationToken.None);

        result.Status.ShouldBe(PlaceSearchStatus.Found);
        result.Items.ShouldBe([_vilnius]);
        _provider.Verify(p => p.SearchAsync("Gedimino pr 1 Vilnius", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public async Task Search_TheTwentyFirstSearchInAMinute_IsRefusedBeforeTheGeocoderIsAsked()
    {
        var service = Service();
        for (var i = 0; i < 20; i++)
        {
            (await service.SearchAsync($"query number {i}", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        }

        var refused = await service.SearchAsync("one more query", Caller, CancellationToken.None);

        refused.Status.ShouldBe(PlaceSearchStatus.RateLimited);
        refused.RetryAfter.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1));
        refused.RetryAfter.ShouldBeLessThanOrEqualTo(TimeSpan.FromMinutes(1));
        ProviderWasCalled(Times.Exactly(20));
        Outcomes().Last().ShouldBe("rate-limited");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public async Task Search_TheWindowSlides_AndAFullMinuteLaterTheCallerMaySearchAgain()
    {
        var service = Service();
        for (var i = 0; i < 20; i++)
        {
            await service.SearchAsync($"query number {i}", Caller, CancellationToken.None);
        }

        _time.Advance(TimeSpan.FromSeconds(59));
        (await service.SearchAsync("too early", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.RateLimited);

        _time.Advance(TimeSpan.FromSeconds(1));
        (await service.SearchAsync("now it is fine", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public async Task Search_CacheHitsCountAgainstTheLimitToo()
    {
        var service = Service();
        for (var i = 0; i < 20; i++)
        {
            (await service.SearchAsync("same query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        }

        (await service.SearchAsync("same query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.RateLimited);
        ProviderWasCalled(Times.Once());
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public async Task Search_TheLimitIsPerCaller_SubjectsAndAddressesAreSeparatePartitions()
    {
        _options.PerCallerLimit = 1;
        var service = Service();

        (await service.SearchAsync("first query", "sub:aaa", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        (await service.SearchAsync("second query", "sub:aaa", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.RateLimited);
        (await service.SearchAsync("third query", "sub:bbb", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        (await service.SearchAsync("fourth query", "ip:203.0.113.5", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        (await service.SearchAsync("fifth query", "ip:203.0.113.5", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.RateLimited);
        (await service.SearchAsync("sixth query", "ip:203.0.113.6", CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_AnIdenticalQuery_IsAnsweredFromTheCache_IgnoringCaseAndWhiteSpace()
    {
        var service = Service();

        await service.SearchAsync("Gedimino pr 1", Caller, CancellationToken.None);
        var second = await service.SearchAsync("  GEDIMINO   PR 1 ", "sub:other", CancellationToken.None);

        second.Items.ShouldBe([_vilnius]);
        ProviderWasCalled(Times.Once());
        Outcomes().ShouldBe(["upstream-ok", "cache-hit"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task Search_AResultIsCachedFor24Hours()
    {
        var service = Service();
        await service.SearchAsync("Vilnius", Caller, CancellationToken.None);

        _time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        await service.SearchAsync("Vilnius", "sub:b", CancellationToken.None);
        ProviderWasCalled(Times.Once());

        _time.Advance(TimeSpan.FromSeconds(1));
        await service.SearchAsync("Vilnius", "sub:c", CancellationToken.None);
        ProviderWasCalled(Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S4")]
    public async Task Search_NothingFound_IsCachedForOneHourOnly()
    {
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(ProviderResult.Found([]));
        var service = Service();

        var first = await service.SearchAsync("zzzzqqq nowhere", Caller, CancellationToken.None);
        first.Status.ShouldBe(PlaceSearchStatus.Found);
        first.Items.ShouldBeEmpty();

        _time.Advance(TimeSpan.FromMinutes(59));
        await service.SearchAsync("zzzzqqq nowhere", "sub:b", CancellationToken.None);
        ProviderWasCalled(Times.Once());

        _time.Advance(TimeSpan.FromMinutes(1));
        await service.SearchAsync("zzzzqqq nowhere", "sub:c", CancellationToken.None);
        ProviderWasCalled(Times.Exactly(2));
        Outcomes().ShouldBe(["upstream-empty", "cache-hit", "upstream-empty"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_TheCacheIsBounded_TheOldestEntryIsEvictedAndLogged()
    {
        _options.CacheMaxEntries = 2;
        var service = Service();

        await service.SearchAsync("first place", Caller, CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(1));
        await service.SearchAsync("second place", Caller, CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(1));
        await service.SearchAsync("third place", Caller, CancellationToken.None);

        ProviderWasCalled(Times.Exactly(3));
        await service.SearchAsync("second place", Caller, CancellationToken.None);
        await service.SearchAsync("third place", Caller, CancellationToken.None);
        ProviderWasCalled(Times.Exactly(3));
        await service.SearchAsync("first place", Caller, CancellationToken.None);
        ProviderWasCalled(Times.Exactly(4));
        _logger.Collector.GetSnapshot().ShouldContain(r => r.Id.Id == 7604 && r.Level == LogLevel.Debug);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_AnUnavailableGeocoder_IsNotCached_AndIsLoggedWithAFixedReason()
    {
        _provider.SetupSequence(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Unavailable("timeout"))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
        var service = Service();

        (await service.SearchAsync("Vilnius", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Unavailable);
        (await service.SearchAsync("Vilnius", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);

        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7601).Message.ShouldContain("reason timeout");
        Outcomes().ShouldBe(["unavailable", "upstream-ok"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_After403Or429_NoRequestIsSentForFiveMinutes_ThenItRecovers()
    {
        _provider.SetupSequence(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Refused(429))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
        var service = Service();

        (await service.SearchAsync("first query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Unavailable);
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7603).Level.ShouldBe(LogLevel.Warning);

        _time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        (await service.SearchAsync("second query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Unavailable);
        ProviderWasCalled(Times.Once());

        _time.Advance(TimeSpan.FromSeconds(1));
        (await service.SearchAsync("third query", Caller, CancellationToken.None)).Status.ShouldBe(PlaceSearchStatus.Found);
        ProviderWasCalled(Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_DuringTheBackOff_ACachedQueryIsStillAnswered()
    {
        _provider.SetupSequence(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Found([_vilnius]))
            .ReturnsAsync(ProviderResult.Refused(403));
        var service = Service();
        await service.SearchAsync("cached query", Caller, CancellationToken.None);
        await service.SearchAsync("other query", Caller, CancellationToken.None);

        var cached = await service.SearchAsync("cached query", Caller, CancellationToken.None);

        cached.Status.ShouldBe(PlaceSearchStatus.Found);
        ProviderWasCalled(Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_WhenTheGateStaysBusy_ForTwoSeconds_TheAnswerIsUnavailable_WithoutCallingTheGeocoder()
    {
        using var held = await _gate.EnterAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        var service = Service();

        var search = service.SearchAsync("Vilnius", Caller, CancellationToken.None);
        for (var i = 0; i < 25; i++)
        {
            await Task.Yield();
        }

        search.IsCompleted.ShouldBeFalse();
        _time.Advance(TimeSpan.FromSeconds(2));
        var result = await search;

        result.Status.ShouldBe(PlaceSearchStatus.Unavailable);
        ProviderWasCalled(Times.Never());
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7602).Level.ShouldBe(LogLevel.Debug);
        Outcomes().ShouldBe(["busy"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_TheGeocoderGetsWhatIsLeftOfTheFiveSecondBudget_NeverLessThanTwoSeconds()
    {
        var budgets = new List<TimeSpan>();
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Callback<string, TimeSpan, CancellationToken>((_, budget, _) => budgets.Add(budget))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));
        var service = Service();

        await service.SearchAsync("fast query", Caller, CancellationToken.None);

        // The gate wait is simulated with a held lease released after 1.5 s of the fake clock.
        var held = await _gate.EnterAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        var slow = service.SearchAsync("slow query", Caller, CancellationToken.None);
        for (var i = 0; i < 25; i++)
        {
            await Task.Yield();
        }

        _time.Advance(TimeSpan.FromMilliseconds(1500));
        held!.Dispose();
        await slow;

        budgets[0].ShouldBe(TimeSpan.FromSeconds(5));
        budgets[1].ShouldBe(TimeSpan.FromMilliseconds(3500));
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_TwoIdenticalQueriesWaitingForTheGate_CostOneUpstreamCall()
    {
        var held = await _gate.EnterAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        var service = Service();
        var first = service.SearchAsync("same place", "sub:a", CancellationToken.None);
        var second = service.SearchAsync("same place", "sub:b", CancellationToken.None);
        for (var i = 0; i < 25; i++)
        {
            await Task.Yield();
        }

        held!.Dispose();
        (await first).Status.ShouldBe(PlaceSearchStatus.Found);
        (await second).Items.ShouldBe([_vilnius]);

        ProviderWasCalled(Times.Once());
        Outcomes().OrderBy(o => o).ShouldBe(["cache-hit", "upstream-ok"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Search_WhenTheVisitorLeaves_TheCancellationPropagates()
    {
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Service().SearchAsync("Vilnius", Caller, new CancellationToken(true)));
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_NoLogRecordAndNoMetricTagContainsTheQueryOrACoordinate()
    {
        const string secretQuery = "Pylimo gatve 17 butas 4 Jonas Jonaitis";
        _provider.SetupSequence(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProviderResult.Unavailable("timeout"))
            .ReturnsAsync(ProviderResult.Unavailable("http-500", 500))
            .ReturnsAsync(ProviderResult.Refused(429));
        _options.CacheMaxEntries = 1;
        var service = Service();

        await service.SearchAsync(secretQuery, Caller, CancellationToken.None);
        await service.SearchAsync(secretQuery + " two", Caller, CancellationToken.None);
        await service.SearchAsync(secretQuery + " three", Caller, CancellationToken.None);
        await service.SearchAsync(secretQuery, Caller, CancellationToken.None);

        var records = _logger.Collector.GetSnapshot();
        records.ShouldNotBeEmpty();
        foreach (var record in records)
        {
            var all = record.Message + " " + string.Join(' ', record.StructuredState?.Select(p => p.Key + "=" + p.Value) ?? []);
            all.ShouldNotContain("Pylimo", Case.Insensitive);
            all.ShouldNotContain("Jonaitis", Case.Insensitive);
            all.ShouldNotContain(Caller);
            all.ShouldNotContain("54.687");
            all.ShouldNotContain("25.279");
        }

        foreach (var measurement in _requests.GetMeasurementSnapshot())
        {
            measurement.Tags.Keys.ShouldBe(["outcome"]);
            ((string)measurement.Tags["outcome"]!).ShouldNotContain("Pylimo");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Search_TheUpstreamDuration_IsRecordedForEveryCallToTheGeocoder()
    {
        using var duration = new MetricCollector<double>(_metrics.UpstreamDuration);
        _provider.Setup(p => p.SearchAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Callback(() => _time.Advance(TimeSpan.FromMilliseconds(250)))
            .ReturnsAsync(ProviderResult.Found([_vilnius]));

        await Service().SearchAsync("Vilnius", Caller, CancellationToken.None);

        duration.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(250, 1);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void CacheKey_IsTheSha256OfTheLowerCasedText_NotTheText()
    {
        var key = PlaceSearchService.CacheKey("Gedimino Pr 1");

        key.Length.ShouldBe(64);
        key.ShouldMatch("^[0-9A-F]{64}$");
        key.ShouldBe(PlaceSearchService.CacheKey("gedimino pr 1"));
        key.ShouldNotBe(PlaceSearchService.CacheKey("gedimino pr 2"));
        key.ShouldNotContain("GEDIMINO");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S8")]
    public void CallerKey_IsTheSubjectOfTheSignedInPersonOnly_NeverAnAddressOrAForwardedHeader()
    {
        var anonymous = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        anonymous.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
        anonymous.Request.Headers["X-Forwarded-For"] = "198.51.100.1";
        Should.Throw<InvalidOperationException>(() => PlaceCaller.KeyOf(anonymous));

        var signedIn = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), "anna.k@example.com", ["User"]), "sid-test-0123456789ab") };
        signedIn.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
        PlaceCaller.KeyOf(signedIn).ShouldBe("sub:3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

        Should.Throw<InvalidOperationException>(() => PlaceCaller.KeyOf(new Microsoft.AspNetCore.Http.DefaultHttpContext()));
    }
}
