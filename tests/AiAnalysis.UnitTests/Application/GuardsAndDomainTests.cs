using AiAnalysis.Application;
using AiAnalysis.Application.Guards;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace AiAnalysis.UnitTests.Application;

/// <summary>Availability (kill switch, key placeholder), options validation, and the domain rules of the AI aggregates.</summary>
public sealed class GuardsAndDomainTests
{
    // ---- availability ----

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("UNSET", true)]
    [InlineData(" unset ", true)]
    [InlineData("sk-real-looking-value", false)]
    [Trait("AC", "FEAT-007/US-7/S1")]
    public void AnthropicKeyOptions_IsMissing_ForEmptyBlankAndThePlaceholder(string? value, bool missing)
    {
        new AnthropicKeyOptions { ApiKey = value }.IsMissing.ShouldBe(missing);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S1")]
    public void Availability_KeyMissing_LogsOneWarningPerInstanceNoMatterHowOftenAsked()
    {
        var logger = new FakeLogger<AiAvailability>();
        var availability = new AiAvailability(Options.Create(new AiOptions()), Options.Create(new AnthropicKeyOptions { ApiKey = "UNSET" }), logger);

        for (var i = 0; i < 5; i++)
        {
            availability.Current.ShouldBe(AiAvailabilityState.KeyMissing);
        }

        logger.Collector.GetSnapshot().Count(record => record.Id.Id == 9001).ShouldBe(1);
        logger.Collector.GetSnapshot().ShouldNotContain(record => record.Message.Contains("UNSET", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S2")]
    public void Availability_KillSwitchWinsOverTheKey()
    {
        var availability = new AiAvailability(Options.Create(new AiOptions { Enabled = false }), Options.Create(new AnthropicKeyOptions { ApiKey = "real" }), new FakeLogger<AiAvailability>());

        availability.Current.ShouldBe(AiAvailabilityState.Disabled);
        availability.IsConfiguredOn.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S1")]
    public void Availability_KeyRejected_StaysRejectedAndNeverLogsTheKey()
    {
        var logger = new FakeLogger<AiAvailability>();
        var availability = new AiAvailability(Options.Create(new AiOptions()), Options.Create(new AnthropicKeyOptions { ApiKey = "super-secret-key" }), logger);

        availability.Current.ShouldBe(AiAvailabilityState.Available);
        availability.MarkKeyInvalid(401);
        availability.MarkKeyInvalid(401);

        availability.Current.ShouldBe(AiAvailabilityState.KeyInvalid);
        logger.Collector.GetSnapshot().Count(record => record.Id.Id == 9003).ShouldBe(1);
        logger.Collector.GetSnapshot().ShouldNotContain(record => record.Message.Contains("super-secret-key", StringComparison.Ordinal));
    }

    // ---- options ----

    [Fact]
    public void AiOptions_Defaults_AreValid_AndHoldTheDesignNumbers()
    {
        var options = new AiOptions();

        new AiOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        options.DailyClaudeCallCap.ShouldBe(200);
        options.PerUserCallsPer24Hours.ShouldBe(25);
        options.MaxCyclesPerListingPerDay.ShouldBe(10);
        options.MaxCallsPerCycle.ShouldBe(5);
        options.MaxImageBytes.ShouldBe(4_500_000);
    }

    [Theory]
    [InlineData(0, 25, 10, 5, "Ai:DailyClaudeCallCap")]
    [InlineData(200, 0, 10, 5, "Ai:PerUserCallsPer24Hours")]
    [InlineData(200, 25, 0, 5, "Ai:MaxCyclesPerListingPerDay")]
    [InlineData(200, 25, 10, 6, "Ai:MaxCallsPerCycle")]
    public void AiOptions_OutOfRange_FailsNamingOnlyTheKey(int daily, int perUser, int cycles, int perCycle, string key)
    {
        var result = new AiOptionsValidator().Validate(null, new AiOptions { DailyClaudeCallCap = daily, PerUserCallsPer24Hours = perUser, MaxCyclesPerListingPerDay = cycles, MaxCallsPerCycle = perCycle });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldStartWith(key);
    }

    // ---- domain ----

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public void AiListing_ClosedAndRemoved_GetAThirtyDayPurgeDate_ActiveHasNone()
    {
        var listing = AiListing.Create(Guid.NewGuid());
        var since = new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);

        listing.ApplyState(1, AiListingStatus.Closed, since, ListingKind.Lost, SpeciesKind.Cat, new DateOnly(2026, 9, 30), new GeoPoint(1, 2), new byte[32]);
        listing.PurgeAfter.ShouldBe(since.AddDays(30));
        listing.ApplyState(2, AiListingStatus.Removed, since.AddDays(1), ListingKind.Lost, SpeciesKind.Cat, new DateOnly(2026, 9, 30), new GeoPoint(1, 2), new byte[32]);
        listing.PurgeAfter.ShouldBe(since.AddDays(31));
        listing.ApplyState(3, AiListingStatus.Active, since.AddDays(2), ListingKind.Lost, SpeciesKind.Cat, new DateOnly(2026, 9, 30), new GeoPoint(1, 2), new byte[32]);
        listing.PurgeAfter.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S1")]
    public void AiListing_SyncPhotos_ReportsAddedAndRemoved_AndKeepsTheStateOfKeptPhotos()
    {
        var listing = AiListing.Create(Guid.NewGuid());
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        listing.SyncPhotos([(a, 0), (b, 1)]);
        listing.Photos.Single(photo => photo.PhotoId == a).MarkAnalysed(ChainHarness.Now);

        var result = listing.SyncPhotos([(a, 0), (c, 1)]);

        result.Changed.ShouldBeTrue();
        result.Removed.Single().PhotoId.ShouldBe(b);
        result.Added.Single().PhotoId.ShouldBe(c);
        listing.Photos.Single(photo => photo.PhotoId == a).State.ShouldBe(PhotoState.Analysed);
        listing.Photos.Single(photo => photo.PhotoId == c).State.ShouldBe(PhotoState.Pending);
        listing.SyncPhotos([(a, 0), (c, 1)]).Changed.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S1")]
    public void AiListing_SyncPhotos_MovesKeptPhotosToTheirNewPosition()
    {
        var listing = AiListing.Create(Guid.NewGuid());
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        listing.SyncPhotos([(a, 0), (b, 1)]);

        listing.SyncPhotos([(b, 0)]);

        listing.OrderedPhotos.Single().Position.ShouldBe(0);
        listing.OrderedPhotos.Single().PhotoId.ShouldBe(b);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void AiPhoto_Fail_AllowsOneRetryTheNextDayThenStops()
    {
        var listing = AiListing.Create(Guid.NewGuid());
        listing.SyncPhotos([(Guid.NewGuid(), 0)]);
        var photo = listing.Photos.Single();
        var retry = ChainHarness.Now.AddHours(14);

        photo.Fail(ChainHarness.Now, retry, permanent: false);
        photo.State.ShouldBe(PhotoState.Failed);
        photo.DeferredUntil.ShouldBe(retry);
        photo.IsDue(retry).ShouldBeTrue();
        photo.IsDue(retry.AddMinutes(-1)).ShouldBeFalse();

        photo.Fail(retry, retry.AddDays(1), permanent: false);
        photo.FailCount.ShouldBe(2);
        photo.DeferredUntil.ShouldBeNull();
        photo.IsDue(retry.AddYears(1)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void AiPhoto_PermanentFailure_NeverRetries()
    {
        var listing = AiListing.Create(Guid.NewGuid());
        listing.SyncPhotos([(Guid.NewGuid(), 0)]);
        var photo = listing.Photos.Single();

        photo.Fail(ChainHarness.Now, ChainHarness.Now.AddDays(1), permanent: true);

        photo.DeferredUntil.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S5")]
    public void ListingWork_Cycles_AreCountedPerUtcDay()
    {
        var work = new ListingWork(Guid.NewGuid());
        var today = new DateOnly(2026, 10, 20);

        work.TryBeginCycle(today, 2).ShouldBeTrue();
        work.TryBeginCycle(today, 2).ShouldBeTrue();
        work.TryBeginCycle(today, 2).ShouldBeFalse();
        ((int)work.CyclesToday).ShouldBe(2);
        work.TryBeginCycle(today.AddDays(1), 2).ShouldBeTrue();
        ((int)work.CyclesToday).ShouldBe(1);
    }

    [Fact]
    public void ListingWork_Request_NeverGoesBack()
    {
        var work = new ListingWork(Guid.NewGuid());

        work.Request(7);
        work.Request(3);

        work.RequestedVersion.ShouldBe(7);
    }

    [Fact]
    public void ListingEmbedding_RequiresExactly1536Dimensions()
    {
        Should.Throw<ArgumentException>(() => new ListingEmbedding(Guid.NewGuid(), "m", new float[10], new byte[32], ChainHarness.Now));
        new ListingEmbedding(Guid.NewGuid(), "m", new float[1536], new byte[32], ChainHarness.Now).Vector.Length.ShouldBe(1536);
    }

    [Fact]
    public void ListingTraits_Apply_UpdatesColourRowsInPlace()
    {
        var id = Guid.NewGuid();
        var traits = new ListingTraits(id, MergedTraits.Empty with { Colours = [new ColourTrait("a", 0.9), new ColourTrait("b", 0.9), new ColourTrait("c", 0.5, true)], Description = "d" }, new byte[32], ChainHarness.Now);

        traits.Apply(MergedTraits.Empty with { Colours = [new ColourTrait("x", 0.8)], Description = "e" }, new byte[32], ChainHarness.Now);

        traits.Colours.Select(colour => (colour.Ordinal, colour.Colour)).ShouldBe([((byte)0, "x")]);
        traits.Description.ShouldBe("e");
    }

    [Fact]
    public void TraitLimits_ClampConfidence_HandlesNaNAndRange()
    {
        TraitLimits.ClampConfidence(double.NaN).ShouldBe(0);
        TraitLimits.ClampConfidence(-1).ShouldBe(0);
        TraitLimits.ClampConfidence(2).ShouldBe(1);
        TraitLimits.ClampConfidence(0.4).ShouldBe(0.4);
    }
}
