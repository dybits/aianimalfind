using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Application;

public sealed class ChipMatchingOptionsValidatorTests
{
    private static readonly ChipMatchingOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "FEAT-017/BR-1")]
    public void Defaults_AreValid()
    {
        _validator.Validate(null, new ChipMatchingOptions()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-017/BR-1")]
    [InlineData(8, 5, 20, "MinKeyLength")]
    [InlineData(24, 5, 20, "MinKeyLength")]
    [InlineData(9, 0, 20, "RedirectTake")]
    [InlineData(9, 11, 20, "RedirectTake")]
    [InlineData(9, 5, 0, "FanOutCap")]
    [InlineData(9, 5, 101, "FanOutCap")]
    public void OutOfRange_IsRejected_AndTheMessageNamesOnlyTheKey(int min, int take, int cap, string key)
    {
        var result = _validator.Validate(null, new ChipMatchingOptions { MinKeyLength = min, RedirectTake = take, FanOutCap = cap });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldStartWith($"ChipMatching:{key} must be");
        result.Failures.Single().ShouldNotContain(min.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ");
    }

    [Fact]
    [Trait("AC", "FEAT-017/BR-1")]
    public void Boundaries_AreValid()
    {
        _validator.Validate(null, new ChipMatchingOptions { MinKeyLength = 9, RedirectTake = 1, FanOutCap = 1 }).Succeeded.ShouldBeTrue();
        _validator.Validate(null, new ChipMatchingOptions { MinKeyLength = 23, RedirectTake = 10, FanOutCap = 100 }).Succeeded.ShouldBeTrue();
    }
}

public sealed class ChipMatchStepTests : IDisposable
{
    private static readonly ChipCounterpartRow _row = new(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "Antakalnis", 54.7, 25.3, null, null);

    private readonly Mock<IChipMatchQueries> _queries = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ChipMatchStep> _logger = new();

    public void Dispose() => _meters.Dispose();

    private ChipMatchStep Step() => new(_queries.Object, Options.Create(new ChipMatchingOptions()), new MainMetrics(_meters), _logger);

    private static Listing WithChip(string? chip) => Listing.Create(ListingBuilder.New(chip: chip), ListingBuilder.Now);

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S6")]
    public async Task Lookup_NoChip_NeverCallsTheQuery()
    {
        (await Step().LookupAsync(WithChip(null), TestContext.Current.CancellationToken)).ShouldBeFalse();

        _queries.Verify(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S5")]
    public async Task Lookup_ShortChip_NeverCallsTheQuery()
    {
        (await Step().LookupAsync(WithChip("12345678"), TestContext.Current.CancellationToken)).ShouldBeFalse();

        _queries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S1")]
    public async Task Lookup_Match_ReturnsTrue_AndCountsMatch()
    {
        var listing = WithChip("981 020 000 123 456");
        _queries.Setup(q => q.FindForRedirectAsync(listing.Id, listing.Type, listing.AuthorId, "981020000123456", 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChipCounterpartRows([_row], false));
        using var collector = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.chip.lookups");

        (await Step().LookupAsync(listing, TestContext.Current.CancellationToken)).ShouldBeTrue();

        collector.GetMeasurementSnapshot().Select(m => m.Tags["outcome"]).ShouldBe(["match"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S5")]
    public async Task Lookup_NoMatch_ReturnsFalse()
    {
        var listing = WithChip("981020000123456");
        _queries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChipCounterpartRows.Empty);
        using var collector = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.chip.lookups");

        (await Step().LookupAsync(listing, TestContext.Current.CancellationToken)).ShouldBeFalse();

        collector.GetMeasurementSnapshot().Select(m => m.Tags["outcome"]).ShouldBe(["none"]);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-6/S1")]
    public async Task Lookup_Match_LogsOneInformationEvent_WithTheTwoIdsAndNoChip()
    {
        var listing = WithChip("981 020 000 123 456");
        _queries.Setup(q => q.FindForRedirectAsync(listing.Id, listing.Type, listing.AuthorId, "981020000123456", 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChipCounterpartRows([_row], false));

        await Step().LookupAsync(listing, TestContext.Current.CancellationToken);

        var record = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(8775);
        record.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Information);
        record.Message.ShouldBe($"Listing {listing.Id} has a chip match with listing {_row.Id}.");
        record.Message.ShouldNotContain("981020000123456");
        record.Message.ShouldNotContain("981 020");
        record.Exception.ShouldBeNull();
        record.StructuredState!.Select(pair => pair.Key).ShouldBe(["ListingId", "CounterpartListingId", "{OriginalFormat}"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-6/S3")]
    public async Task Lookup_NoMatch_ShortKeyOrNoChip_LogsNothing()
    {
        _queries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChipCounterpartRows.Empty);

        await Step().LookupAsync(WithChip("981020000123456"), TestContext.Current.CancellationToken);
        await Step().LookupAsync(WithChip("12345678"), TestContext.Current.CancellationToken);
        await Step().LookupAsync(WithChip(null), TestContext.Current.CancellationToken);

        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-6/S2")]
    public void ChipMatchFound_HasAUniqueEventId_AmongTheMainLogIds()
    {
        var ids = typeof(MainLog).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(method => method.GetCustomAttributes(typeof(Microsoft.Extensions.Logging.LoggerMessageAttribute), false).Cast<Microsoft.Extensions.Logging.LoggerMessageAttribute>().SingleOrDefault())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.EventId)
            .ToList();

        ids.Count(id => id == 8775).ShouldBe(1);
        ids.Distinct().Count().ShouldBe(ids.Count);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S8")]
    public async Task Lookup_QueryThrows_ReturnsFalse_AndLogsWithoutChip()
    {
        var listing = WithChip("981020000123456");
        _queries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("981020000123456"));
        using var collector = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.chip.lookups");

        (await Step().LookupAsync(listing, TestContext.Current.CancellationToken)).ShouldBeFalse();

        collector.GetMeasurementSnapshot().Select(m => m.Tags["outcome"]).ShouldBe(["failed"]);
        var record = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(8772);
        record.Message.ShouldNotContain("981020000123456");
        record.Exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S8")]
    public async Task Lookup_Cancelled_Rethrows()
    {
        var listing = WithChip("981020000123456");
        _queries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Step().LookupAsync(listing, TestContext.Current.CancellationToken));
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-3/S2")]
    [Trait("AC", "FEAT-017/US-3/S3")]
    [InlineData(null, "981020000123456", true)]
    [InlineData("981020000123456", "981020000123456", false)]
    [InlineData("981020000123456", "981020000999999", true)]
    [InlineData("981020000123456", null, false)]
    [InlineData("981020000123456", "12345678", false)]
    [InlineData(null, null, false)]
    public void ShouldLookupAfterEdit_Table(string? before, string? after, bool expected)
    {
        Step().ShouldLookupAfterEdit(before, after).ShouldBe(expected);
    }
}

public sealed class ChipFanOutTests : IDisposable
{
    private static readonly DateTimeOffset _now = ListingBuilder.Now;
    private static readonly Guid _loser = Guid.NewGuid();
    private static readonly Guid _author = Guid.NewGuid();

    private readonly Mock<IChipMatchQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IOutbox> _outbox = new(MockBehavior.Strict);
    private readonly Mock<IAiSignals> _signals = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ChipFanOut> _logger = new();
    private readonly List<Guid> _outboxIds = [];
    private readonly List<Guid> _bumped = [];

    public ChipFanOutTests()
    {
        _outbox.Setup(o => o.AddListingStateChanged(It.IsAny<Guid>(), _now)).Callback<Guid, DateTimeOffset>((id, _) => _outboxIds.Add(id));
        _signals.Setup(s => s.BumpAsync(It.IsAny<Guid>(), _now, It.IsAny<CancellationToken>())).Callback<Guid, DateTimeOffset, CancellationToken>((id, _, _) => _bumped.Add(id)).Returns(Task.CompletedTask);
    }

    public void Dispose() => _meters.Dispose();

    private ChipFanOut FanOut(int cap = 20) => new(_queries.Object, _outbox.Object, _signals.Object, Options.Create(new ChipMatchingOptions { FanOutCap = cap }), new MainMetrics(_meters), _logger);

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task OnLoss_TwoCounterparts_OutboxAndBumpEach()
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        _queries.Setup(q => q.GetFanOutIdsAsync("981020000123456", ListingType.Found, _author, 21, It.IsAny<CancellationToken>())).ReturnsAsync(ids);

        await FanOut().OnLossAsync(_loser, ListingType.Lost, _author, "981020000123456", _now, TestContext.Current.CancellationToken);

        _outboxIds.ShouldBe(ids);
        _bumped.ShouldBe(ids);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-1/S5")]
    [InlineData(null)]
    [InlineData("12345678")]
    public async Task OnLoss_NoKey_DoesNothing(string? chip)
    {
        await FanOut().OnLossAsync(_loser, ListingType.Lost, _author, chip, _now, TestContext.Current.CancellationToken);

        _queries.VerifyNoOtherCalls();
        _outboxIds.ShouldBeEmpty();
        _bumped.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public async Task OnLoss_OverCap_RefreshesCapAndLogsCountOnly()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        _queries.Setup(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), 4, It.IsAny<CancellationToken>())).ReturnsAsync(ids);

        await FanOut(cap: 3).OnLossAsync(_loser, ListingType.Found, _author, "981020000123456", _now, TestContext.Current.CancellationToken);

        _outboxIds.ShouldBe(ids.Take(3));
        var capped = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8774);
        capped.Message.ShouldNotContain("981020000123456");
        capped.Message.ShouldContain("3");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S4")]
    public async Task OnLoss_UsesOppositeTypeAndExcludesOwnAuthor()
    {
        _queries.Setup(q => q.GetFanOutIdsAsync("981020000123456", ListingType.Lost, _author, 21, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        await FanOut().OnLossAsync(_loser, ListingType.Found, _author, "981020000123456", _now, TestContext.Current.CancellationToken);

        _queries.VerifyAll();
        _outboxIds.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task OnDismissed_BumpsOnlyOwnListing()
    {
        await FanOut().OnDismissedAsync(_loser, _now, TestContext.Current.CancellationToken);

        _outboxIds.ShouldBe([_loser]);
        _bumped.ShouldBe([_loser]);
        _queries.VerifyNoOtherCalls();
    }
}
