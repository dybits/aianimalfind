using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>FEAT-022 US-5: the tiers of the AI suggestions (default 30 / 20 / 10 / 5 %), the counts, the skipped empty tier and the stable order.</summary>
public sealed class MatchTierTests
{
    private static readonly IReadOnlyList<int> _borders = MatchDisplayOptions.DefaultBorders;

    private readonly Mock<IChipMatchQueries> _chip = new();
    private readonly Mock<IMatchDismissals> _dismissals = new();
    private readonly Listing _ownListing = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: null);
    private readonly HashSet<Guid> _gone = [];

    public MatchTierTests()
    {
        _chip.Setup(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, ListingType _, Guid _, CancellationToken _) => [.. ids.Where(id => !_gone.Contains(id)).Select(Card)]);
        _dismissals.Setup(d => d.GetDismissedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ChipCounterpartRow Card(Guid id) =>
        new(id, "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 15), "Antakalnis", 54.7, 25.3, Guid.NewGuid(), null);

    private static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    private static AiMatchItem Item(int n, double score) => new(Id(n), score, "Under1Km", 2, ["SameSpecies"]);

    private Task<VectorMatchPage> Build(IEnumerable<AiMatchItem> items, int? tier, MatchDisplayOptions? display = null, IReadOnlyList<ChipCounterpartRow>? chipShown = null) =>
        VectorMatches.BuildAsync(
            new AiMatchesDocument("Analysed", null, [.. items]),
            ManageListingFixture.RowOf(_ownListing),
            _ownListing.Id,
            _chip.Object,
            _dismissals.Object,
            chipShown ?? [],
            tier,
            display ?? new MatchDisplayOptions(),
            Ct);

    private static readonly double[] _defaultScores = [0.85, 0.40, 0.25, 0.15, 0.07];

    private static AiMatchItem[] Default() => [.. _defaultScores.Select((score, i) => Item(i + 1, score))];

    private static int[] Percents(VectorMatchPage page) => [.. page.Items.Select(i => i.ScorePercent)];

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S1")]
    [Trait("AC", "FEAT-022/US-1/S3")]
    [InlineData(0.985, 0)]
    [InlineData(0.963, 0)]
    [InlineData(0.886, 0)]
    [InlineData(0.750, 0)]
    [InlineData(0.508, 0)]
    [InlineData(0.187, 2)]
    [InlineData(0.852, 0)]
    [InlineData(0.729, 0)]
    [InlineData(0.156, 2)]
    [InlineData(0.607, 0)]
    [InlineData(0.137, 2)]
    [InlineData(0.788, 0)]
    [InlineData(0.197, 1)] // shown as 20 %, so first reveal (story text says 10-20: tier follows the shown whole percentage, US-5 S7)
    public void WorkedExampleScores_LandInTheTiersOfTheStory(double score, int tier) =>
        VectorMatches.TierOf(VectorMatches.PercentOf(score), _borders).ShouldBe(tier);

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S1")]
    public async Task Default_ShowsOnlyThirtyPercentAndMore_WithTheHiddenCount()
    {
        var page = await Build(Default(), 0);

        Percents(page).ShouldBe([85, 40]);
        (page.ShownTier, page.HiddenCount, page.NextTier).ShouldBe((0, 3, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S2")]
    public async Task EveryPress_AddsTheNextTier_UntilNothingIsHidden()
    {
        var first = await Build(Default(), 1);
        var second = await Build(Default(), 2);
        var third = await Build(Default(), 3);

        Percents(first).ShouldBe([85, 40, 25]);
        (first.HiddenCount, first.NextTier).ShouldBe((2, 2));
        Percents(second).ShouldBe([85, 40, 25, 15]);
        (second.HiddenCount, second.NextTier).ShouldBe((1, 3));
        Percents(third).ShouldBe([85, 40, 25, 15, 7]);
        (third.HiddenCount, third.NextTier).ShouldBe((0, null));
        third.ShownTier.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S6")]
    public async Task AnEmptyTier_IsSkipped_OnePressAddsTheNextNonEmptyOne()
    {
        AiMatchItem[] items = [Item(1, 0.85), Item(2, 0.07)];

        var page = await Build(items, 0);
        var pressed = await Build(items, page.NextTier!.Value);

        (page.HiddenCount, page.NextTier).ShouldBe((1, 3));
        Percents(pressed).ShouldBe([85, 7]);
        (pressed.HiddenCount, pressed.NextTier).ShouldBe((0, null));
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S7")]
    [InlineData(100, 0)]
    [InlineData(30, 0)]
    [InlineData(29, 1)]
    [InlineData(20, 1)]
    [InlineData(19, 2)]
    [InlineData(10, 2)]
    [InlineData(9, 3)]
    [InlineData(5, 3)]
    [InlineData(4, -1)]
    [InlineData(0, -1)]
    public void TierOf_UsesTheDisplayedWholePercentage(int percent, int tier) => VectorMatches.TierOf(percent, _borders).ShouldBe(tier);

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S7")]
    public async Task Score0296_IsShownAs30Percent_AndSitsInTheDefaultList()
    {
        var page = await Build([Item(1, 0.296)], 0);

        Percents(page).ShouldBe([30]);
        page.HiddenCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S7")]
    public async Task Score0294_IsShownAs29Percent_AndWaitsInTheSecondTier()
    {
        var page = await Build([Item(1, 0.294)], 0);

        page.Items.ShouldBeEmpty();
        (page.HiddenCount, page.NextTier).ShouldBe((1, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S10")]
    public async Task Score0049_ShowsAsFivePercent_ButIsNeverReturned_InAnyTier()
    {
        foreach (var tier in new int?[] { 0, 1, 2, 3, null })
        {
            var page = await Build([Item(1, 0.049)], tier);

            page.Items.ShouldBeEmpty();
            page.HiddenCount.ShouldBe(0);
            page.NextTier.ShouldBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S10")]
    public async Task ExactlyFivePercent_IsShownInTheLastTier()
    {
        var page = await Build([Item(1, 0.05)], 3);

        Percents(page).ShouldBe([5]);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S8")]
    public async Task NothingFromFivePercent_NoItemsAndNothingHidden()
    {
        var page = await Build([Item(1, 0.03), Item(2, 0.01)], 0);

        page.Items.ShouldBeEmpty();
        (page.HiddenCount, page.NextTier).ShouldBe((0, null));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S9")]
    public async Task OnlyWeakPairs_ShowNoItems_ButSayHowManyAreHidden()
    {
        var page = await Build([Item(1, 0.25), Item(2, 0.12)], 0);

        page.Items.ShouldBeEmpty();
        (page.HiddenCount, page.NextTier).ShouldBe((2, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S3")]
    public async Task Order_BestFirst_AfterEveryReveal_AndForStaff()
    {
        foreach (var tier in new int?[] { 0, 1, 2, 3, null })
        {
            var page = await Build(Default().Reverse(), tier);

            Percents(page).ShouldBe([.. Percents(page).OrderByDescending(p => p)]);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S3")]
    public async Task Order_TiesByCounterpartId_AndStableForAnyInputOrder()
    {
        AiMatchItem[] items = [Item(3, 0.5), Item(1, 0.5), Item(2, 0.5), Item(5, 0.7), Item(4, 0.5)];

        var forward = await Build(items, 0);
        var shuffled = await Build(items.Reverse().OrderBy(i => i.CounterpartListingId.GetHashCode()), 0);

        forward.Items.Select(i => i.ListingId).ShouldBe([Id(5), Id(1), Id(2), Id(3), Id(4)]);
        shuffled.Items.Select(i => i.ListingId).ShouldBe(forward.Items.Select(i => i.ListingId));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S12")]
    public async Task Staff_GetEverythingFromTheFloor_AtOnce_NoReveal()
    {
        var page = await Build(Default().Append(Item(6, 0.049)), tier: null);

        Percents(page).ShouldBe([85, 40, 25, 15, 7]);
        (page.ShownTier, page.HiddenCount, page.NextTier).ShouldBe((3, 0, null));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S1")]
    public async Task DismissedAndGoneCounterparts_AreNotCountedAsHidden()
    {
        _dismissals.Setup(d => d.GetDismissedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid> { Id(3) });
        _gone.Add(Id(4));

        var page = await Build(Default(), 0);

        // 25 % is dismissed and 15 % is no longer Active: only the 7 % pair is still hidden.
        (page.HiddenCount, page.NextTier).ShouldBe((1, 3));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S11")]
    public async Task ChipCounterpart_IsNotRepeatedAsAVectorItem_AndIgnoresTiers()
    {
        var chipShown = new[] { Card(Id(1)) };
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid> { Id(1) });

        var page = await Build(Default(), 0, chipShown: chipShown);

        Percents(page).ShouldBe([40]);
        page.HiddenCount.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S1")]
    public async Task MaxItems_CapsTheShownPart_Only()
    {
        AiMatchItem[] items = [.. Enumerable.Range(1, 60).Select(n => Item(n, 0.9)), Item(100, 0.07)];

        var page = await Build(items, 0, new MatchDisplayOptions { MaxItems = 50 });

        page.Items.Count.ShouldBe(50);
        page.HiddenCount.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public async Task ConfiguredBorders_ChangeTheTiers()
    {
        var display = new MatchDisplayOptions { TierBordersPercent = [50, 10] };

        var page = await Build(Default(), 0, display);

        Percents(page).ShouldBe([85]);
        (page.HiddenCount, page.NextTier).ShouldBe((3, 1));
    }
}

/// <summary>FEAT-022 US-3: the display settings and their binding.</summary>
public sealed class MatchDisplayOptionsTests
{
    private static readonly MatchDisplayOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void Defaults_AreValid_AndResolveToThirtyTwentyTenFive()
    {
        var options = new MatchDisplayOptions();

        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
        options.Borders.ShouldBe([30, 20, 10, 5]);
        options.MaxItems.ShouldBe(50);
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-3/S5")]
    [InlineData(new[] { 5, 10, 20, 30 })]
    [InlineData(new[] { 30, 30, 10 })]
    [InlineData(new[] { 30 })]
    [InlineData(new int[0])]
    [InlineData(new[] { 101, 50 })]
    [InlineData(new[] { 30, 0 })]
    [InlineData(new[] { 90, 80, 70, 60, 50, 40, 30 })]
    public void InvalidBorders_FailNamingTheKey_NeverTheValues(int[] borders)
    {
        var result = _validator.Validate(null, new MatchDisplayOptions { TierBordersPercent = borders });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldContain(f => f.StartsWith("MatchDisplay:TierBordersPercent ", StringComparison.Ordinal));
        result.Failures.ShouldAllBe(f => !f.Contains("101", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-3/S5")]
    [InlineData(0)]
    [InlineData(101)]
    public void MaxItemsOutOfRange_Fails(int maxItems)
    {
        var result = _validator.Validate(null, new MatchDisplayOptions { MaxItems = maxItems });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldContain(f => f.StartsWith("MatchDisplay:MaxItems ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void AConfiguredArray_ReplacesTheDefaults_InsteadOfBeingAppended()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MatchDisplay:TierBordersPercent:0"] = "60",
                ["MatchDisplay:TierBordersPercent:1"] = "25",
                ["MatchDisplay:MaxItems"] = "20",
            })
            .Build();

        var options = configuration.GetSection(MatchDisplayOptions.SectionName).Get<MatchDisplayOptions>()!;

        options.Borders.ShouldBe([60, 25]);
        options.MaxItems.ShouldBe(20);
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void NoConfiguredArray_ResolvesTheDefaults()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["MatchDisplay:MaxItems"] = "20" }).Build();

        configuration.GetSection(MatchDisplayOptions.SectionName).Get<MatchDisplayOptions>()!.Borders.ShouldBe([30, 20, 10, 5]);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void TheShippedAppsettings_BindToTheDefaults()
    {
        var path = Path.Combine(SourceTree.MainApi, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path).Build();

        var options = configuration.GetSection(MatchDisplayOptions.SectionName).Get<MatchDisplayOptions>()!;

        options.Borders.ShouldBe([30, 20, 10, 5]);
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }
}
