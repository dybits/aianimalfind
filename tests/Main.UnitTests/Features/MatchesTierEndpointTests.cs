using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Matches;
using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>FEAT-022 US-5: the optional <c>tier</c> query of <c>GET /api/listings/{id}/matches</c> and the three additive response fields.</summary>
public sealed class MatchesTierEndpointTests : IDisposable
{
    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingQueries> _queries = new();
    private readonly Mock<IChipMatchQueries> _chip = new();
    private readonly Mock<IAiResultsReader> _results = new();
    private readonly Listing _own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: null);

    public MatchesTierEndpointTests()
    {
        _chip.Setup(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _queries.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));
        _chip.Setup(c => c.FindForListingAsync(_own.Id, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, ListingType _, Guid _, CancellationToken _) =>
                [.. ids.Select(id => new ChipCounterpartRow(id, "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 15), "Antakalnis", 54.7, 25.3, Guid.NewGuid(), null))]);
        Document(0.85, 0.40, 0.25, 0.15, 0.07);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Document(params double[] scores) =>
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new AiResultsRead(
            AiResultsStatus.Read,
            new AiMatchesDocument("Analysed", null, [.. scores.Select((score, i) => new AiMatchItem(new Guid($"00000000-0000-0000-0000-{i + 1:D12}"), score, "Under1Km", 2, ["SameSpecies"]))])));

    private GetListingMatchesHandler Handler()
    {
        var seen = new Mock<IMatchSeen>();
        var dismissals = new Mock<IMatchDismissals>();
        dismissals.Setup(d => d.GetDismissedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        return new GetListingMatchesHandler(
            _queries.Object,
            _chip.Object,
            _results.Object,
            seen.Object,
            dismissals.Object,
            MatchContactStubs.NoConfirmations(),
            MatchContactStubs.NoRequests(),
            Options.Create(new Main.Application.ContactRequests.ContactRequestsOptions()),
            Options.Create(new ChipMatchingOptions()),
            Options.Create(new MatchDisplayOptions()),
            TimeProvider.System,
            new Main.Application.Observability.MainMetrics(_meters),
            new FakeLogger<GetListingMatchesHandler>());
    }

    private Task<IResult> Call(string? tier, ClaimsPrincipal? principal = null) =>
        MatchesEndpoints.MatchesAsync(_own.Id, principal ?? MultipartRequest.Principal(ListingBuilder.AuthorId), Handler(), Options.Create(new MatchDisplayOptions()), Ct, tier);

    private async Task<JsonObject> Json(string? tier)
    {
        var result = await Call(tier);
        return JsonSerializer.SerializeToNode(result.ShouldBeOfType<Ok<ListingMatchesResponse>>().Value, JsonForTests.Options)!.AsObject();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S1")]
    public async Task NoTier_IsTierZero()
    {
        var json = await Json(tier: null);

        json["shownTier"]!.GetValue<int>().ShouldBe(0);
        json["items"]!.AsArray().Count.ShouldBe(2);
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S4")]
    [InlineData("-1")]
    [InlineData("4")]
    [InlineData("99")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("")]
    [InlineData(" 1")]
    [InlineData("+1")]
    public async Task InvalidTier_Is400WithTheTierKey_AndNeverReachesTheHandler(string tier)
    {
        var result = await Call(tier);

        var details = result.ShouldBeOfType<ValidationProblem>().ProblemDetails;
        details.Errors.Keys.ShouldBe(["tier"]);
        details.Errors["tier"].ShouldBe(["tier.invalid"]);
        _queries.Invocations.ShouldBeEmpty();
        _results.Invocations.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S2")]
    [InlineData("0", 2)]
    [InlineData("1", 3)]
    [InlineData("2", 4)]
    [InlineData("3", 5)]
    public async Task ValidTier_IsPassedThrough(string tier, int expectedItems)
    {
        var json = await Json(tier);

        json["shownTier"]!.GetValue<int>().ShouldBe(int.Parse(tier, System.Globalization.CultureInfo.InvariantCulture));
        json["items"]!.AsArray().Count.ShouldBe(expectedItems);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S4")]
    public async Task Response_KeepsAllOldFields_AndAddsTheNewOnes()
    {
        var json = await Json("0");

        json.Select(p => p.Key).ShouldBe(["analysisState", "chipItems", "moreChipMatches", "items", "shownTier", "hiddenCount", "nextTier", "dismissedItems"], ignoreOrder: true);
        (json["hiddenCount"]!.GetValue<int>(), json["nextTier"]!.GetValue<int>()).ShouldBe((3, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S2")]
    public async Task NextTier_IsOmitted_WhenNothingIsHidden()
    {
        var json = await Json("3");

        json["hiddenCount"]!.GetValue<int>().ShouldBe(0);
        json.ContainsKey("nextTier").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S13")]
    public async Task Anonymous_Is401_ForAnyTier()
    {
        var result = await Call("1", new ClaimsPrincipal(new ClaimsIdentity()));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _queries.Invocations.ShouldBeEmpty();
    }
}
