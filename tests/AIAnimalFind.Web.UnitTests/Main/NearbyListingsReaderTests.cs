using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-035 slice 3: the nearby listings under a listing page - what is asked, what is kept, and that nothing ever throws or slows the page by more than the limit.</summary>
public sealed class NearbyListingsReaderTests
{
    private static readonly Guid _self = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly ApproximateLocationWire _point = new(54.7233, 25.3327, 500);

    private static ListingSummaryWire Item(Guid? id = null, double? km = 1.5) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 2),
        ApproxDistanceKm = km,
        CreatedAt = new DateTimeOffset(2026, 10, 2, 8, 0, 0, TimeSpan.Zero),
    };

    private static Mock<IMainApiClient> MainReturning(MainResult<ListingPageWire> answer)
    {
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);
        main.Setup(m => m.SearchNearbyAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(answer);
        return main;
    }

    private static MainResult<ListingPageWire> Page(params ListingSummaryWire[] items) => MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [.. items], Page = 1, PageSize = 5, Total = items.Length });

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task Asks_ForTheSameSpeciesAroundThePublicPoint_TenKilometres_NewestFirst_FiveOfThem()
    {
        SearchListingsRequest? seen = null;
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);
        main.Setup(m => m.SearchNearbyAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SearchListingsRequest, CancellationToken>((request, _) => seen = request)
            .ReturnsAsync(Page());

        await new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync("Dog", _point, _self, CancellationToken.None);

        seen.ShouldNotBeNull();
        seen.Species.ShouldBe("Dog");
        seen.Latitude.ShouldBe(54.7233);
        seen.Longitude.ShouldBe(25.3327);
        seen.RadiusKm.ShouldBe(10);
        seen.Sort.ShouldBe("newest");
        seen.Page.ShouldBe(1);
        seen.PageSize.ShouldBe(5);
        seen.Type.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task RemovesTheViewedListing_KeepsFour_AndOnlyThePublicCardFields()
    {
        var items = new[] { Item(), Item(_self), Item(), Item(), Item() };
        var reader = new NearbyListingsReader(MainReturning(Page(items)).Object, NullLogger<NearbyListingsReader>.Instance);

        var result = await reader.GetAsync("Cat", _point, _self, CancellationToken.None);

        result.Count.ShouldBe(4);
        result.ShouldNotContain(item => item.Id == _self);
        result.Select(item => item.Id).ShouldBe(items.Where(item => item.Id != _self).Take(4).Select(item => item.Id));
        result.ShouldAllBe(item => item.ApproxDistanceKm == null && item.CreatedAt == default);
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-5")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Dragon")]
    public async Task AnUnknownSpecies_MakesNoCall(string? species)
    {
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);

        var result = await new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync(species, _point, _self, CancellationToken.None);

        result.ShouldBeEmpty();
        main.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task WakingTimeoutOrOutage_IsAnEmptyList_NotAnError()
    {
        foreach (var reason in new[] { MainUnavailableReason.Waking, MainUnavailableReason.Timeout, MainUnavailableReason.ConnectionFailed, MainUnavailableReason.ServerError })
        {
            var main = MainReturning(MainResult<ListingPageWire>.Failed(MainFailure.Unavailable(reason)));

            (await new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync("Cat", _point, _self, CancellationToken.None)).ShouldBeEmpty();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task TooManyRequests_IsAnEmptyList()
    {
        var main = MainReturning(MainResult<ListingPageWire>.Failed(new MainFailure(429, null, MainFailure.NoFieldErrors, null, null, null)));

        (await new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync("Cat", _point, _self, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task AnExceptionOfTheClient_IsAnEmptyList()
    {
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);
        main.Setup(m => m.SearchNearbyAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));

        (await new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync("Cat", _point, _self, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task TheLimit_CutsASlowCall_ToAnEmptyList_AndLogsOneLineWithoutIdOrCoordinates()
    {
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);
        main.Setup(m => m.SearchNearbyAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (SearchListingsRequest _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Page();
            });
        var lines = new List<string>();
        var reader = new NearbyListingsReader(main.Object, new CapturingLogger(lines)) { Limit = TimeSpan.FromMilliseconds(30) };

        var result = await reader.GetAsync("Cat", _point, _self, CancellationToken.None);

        result.ShouldBeEmpty();
        lines.Count.ShouldBe(1);
        lines[0].ShouldNotContain(_self.ToString("D"));
        lines[0].ShouldNotContain("54.72");
        lines[0].ShouldNotContain("25.33");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task TheLimit_IsHandedToTheClientAsTheCallersToken_AndIsOneAndAHalfSeconds()
    {
        NearbyListingsReader.DefaultLimit.ShouldBe(TimeSpan.FromMilliseconds(1500));
        new NearbyListingsReader(MainReturning(Page()).Object, NullLogger<NearbyListingsReader>.Instance).Limit.ShouldBe(TimeSpan.FromMilliseconds(1500));

        CancellationToken seen = default;
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);
        main.Setup(m => m.SearchNearbyAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SearchListingsRequest, CancellationToken>((_, token) => seen = token)
            .ReturnsAsync(Page());

        await new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync("Cat", _point, _self, CancellationToken.None);

        seen.CanBeCanceled.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task ARealAbortOfTheRequest_EndsTheCall_InsteadOfBeingHidden()
    {
        using var abort = new CancellationTokenSource();
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);
        main.Setup(m => m.SearchNearbyAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (SearchListingsRequest _, CancellationToken token) =>
            {
                await abort.CancelAsync();
                token.ThrowIfCancellationRequested();
                return Page();
            });

        await Should.ThrowAsync<OperationCanceledException>(() => new NearbyListingsReader(main.Object, NullLogger<NearbyListingsReader>.Instance).GetAsync("Cat", _point, _self, abort.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task OnlyTheViewedListingNearby_IsAnEmptyList_SoTheBlockIsHidden()
    {
        var reader = new NearbyListingsReader(MainReturning(Page(Item(_self))).Object, NullLogger<NearbyListingsReader>.Instance);

        (await reader.GetAsync("Cat", _point, _self, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task FewerThanFourNeighbours_AreAllKept()
    {
        var reader = new NearbyListingsReader(MainReturning(Page(Item(), Item(_self), Item())).Object, NullLogger<NearbyListingsReader>.Instance);

        (await reader.GetAsync("Cat", _point, _self, CancellationToken.None)).Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public void BrowseAll_UsesThePublicPointRoundedToThreeDecimals_AndNothingElse()
    {
        SearchListingsRequest.NearbyLink("Dog", 54.72334, 25.33275, 10).ShouldBe("/listings?species=Dog&lat=54.723&lon=25.333&radiusKm=10&page=1");
    }

    private sealed class CapturingLogger(List<string> lines) : ILogger<NearbyListingsReader>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Add(formatter(state, exception));
    }
}
