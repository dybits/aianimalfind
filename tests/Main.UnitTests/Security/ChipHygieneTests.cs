using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Close;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Details;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Security;

/// <summary>
/// FEAT-017 US-7 (chip privacy): the chip number never appears in a log, a metric, a response, a result document, a route or a port. Every flow
/// that touches a chip runs with a recognisable sentinel (also inside exception messages) and the sinks are searched for it.
/// </summary>
public sealed class ChipHygieneTests : IDisposable
{
    private const string Sentinel = "SENTINEL981020000123";

    // The listener sees every MainMetrics meter in the process, including those of tests running in parallel, so the sink must be
    // thread-safe and is read through a snapshot (a plain List failed now and then with "collection was modified").
    private readonly ConcurrentQueue<(string Instrument, string Tag, string Value)> _tags = new();
    private readonly MeterListener _listener = new();
    private readonly List<FakeLogRecord> _logs = [];

    public ChipHygieneTests()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == MainMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                _tags.Enqueue((instrument.Name, tag.Key, tag.Value?.ToString() ?? string.Empty));
            }
        });
        _listener.SetMeasurementEventCallback<double>((instrument, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                _tags.Enqueue((instrument.Name, tag.Key, tag.Value?.ToString() ?? string.Empty));
            }
        });
        _listener.Start();
    }

    public void Dispose() => _listener.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Sha256Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void AssertNoChip(string text, string where)
    {
        text.ShouldNotContain(Sentinel, Case.Insensitive, where);
        text.ShouldNotContain(Sha256Hex(Sentinel), Case.Insensitive, where);
        text.ShouldNotContain(Sha256Hex(Sentinel.ToLowerInvariant()), Case.Insensitive, where);
    }

    private static ChipCounterpartRow Row() =>
        new(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "Antakalnis", 54.7, 25.3, null, ListingBuilder.Now);

    private async Task RunFlowsAsync()
    {
        var sentinelFailure = new TimeoutException("failed near " + Sentinel);

        // create: lookup fails with a message that quotes the chip; then a database failure
        using (var create = new CreateListingFixture())
        {
            create.WithQuota().WithIds(0).WithTransaction();
            create.ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(sentinelFailure);
            await create.Handler().HandleAsync(CreateListingFixture.Command(ListingType.Lost, photos: 0, chip: "981020000123456"), Ct);
            _logs.AddRange(create.Logger.Collector.GetSnapshot());
            _logs.AddRange(create.ChipLogger.Collector.GetSnapshot());
        }

        // create: the lookup finds a match (FEAT-022: the Information event 8775 must carry the two listing ids and no chip)
        using (var matching = new CreateListingFixture())
        {
            matching.WithQuota().WithIds(0).WithTransaction();
            matching.ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChipCounterpartRows([Row()], false));
            await matching.Handler().HandleAsync(CreateListingFixture.Command(ListingType.Lost, photos: 0, chip: "981020000123456"), Ct);
            _logs.AddRange(matching.Logger.Collector.GetSnapshot());
            _logs.AddRange(matching.ChipLogger.Collector.GetSnapshot());
            matching.ChipLogger.Collector.GetSnapshot().Count(record => record.Id.Id == 8775).ShouldBe(1);
        }

        using (var failing = new CreateListingFixture())
        {
            failing.WithQuota().WithIds(0).WithTransaction(saveFailure: new InvalidOperationException("insert failed " + Sentinel));
            failing.ListingStored = false;
            await failing.Handler().HandleAsync(CreateListingFixture.Command(ListingType.Lost, photos: 0, chip: "981020000123456"), Ct);
            _logs.AddRange(failing.Logger.Collector.GetSnapshot());
        }

        // edit: chip changed; the fan-out is over its cap and the query fails once
        using (var manage = new ManageListingFixture())
        {
            var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0, chip: "981020000123456");
            manage.WithRow(stored).WithTransaction(stored).WithChecksPassing();
            manage.ChipQueries.Setup(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([.. Enumerable.Range(0, 25).Select(_ => Guid.NewGuid())]);
            await manage.EditHandler().HandleAsync(ManageListingFixture.Edit(chip: "981020000999999", type: ListingType.Lost), Ct);
            _logs.AddRange(manage.EditLogger.Collector.GetSnapshot());
            _logs.AddRange(manage.ChipLogger.Collector.GetSnapshot());
            _logs.AddRange(manage.FanOutLogger.Collector.GetSnapshot());
        }

        // close and delete
        using (var manage = new ManageListingFixture())
        {
            var closeLogger = new FakeLogger<CloseListingHandler>();
            manage.WithTransaction(ManageListingFixture.StoredListing(chip: "981020000123456"));
            await new CloseListingHandler(new CloseListingValidator(), manage.UnitOfWork.Object, manage.Listings.Object, manage.Lifecycle.Object, manage.Outbox.Object, manage.Signal.Object, manage.FanOut(), manage.Time, closeLogger)
                .HandleAsync(new CloseListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId, CloseReason.Reunited), Ct);
            _logs.AddRange(closeLogger.Collector.GetSnapshot());
            _logs.AddRange(manage.FanOutLogger.Collector.GetSnapshot());
        }

        using (var manage = new ManageListingFixture())
        {
            var deleteLogger = new FakeLogger<DeleteListingHandler>();
            manage.WithTransaction(ManageListingFixture.StoredListing(chip: "981020000123456")).WithDeletes();
            await new DeleteListingHandler(manage.UnitOfWork.Object, manage.Listings.Object, manage.Lifecycle.Object, manage.Outbox.Object, manage.Signal.Object, manage.FanOut(), manage.Time, deleteLogger)
                .HandleAsync(new DeleteListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), Ct);
            _logs.AddRange(deleteLogger.Collector.GetSnapshot());
        }

        // moderator removal
        using (var moderation = new ModerationFixture())
        {
            var listing = ModerationFixture.StoredListing();
            typeof(Listing).GetProperty(nameof(Listing.ChipNumber))!.SetValue(listing, "981020000123456");
            moderation.WithStored(listing).WithStaffView(listing);
            await moderation.Remove().HandleAsync(ModerationFixture.Command(), Ct);
            _logs.AddRange(moderation.Logger.Collector.GetSnapshot());
        }

        // dispatcher: the hold query fails with a message that quotes the chip
        using (var meters = new TestMeterFactory())
        {
            var store = new Mock<IListingStateOutboxStore>();
            var writer = new Mock<IListingStateWriter>();
            var chip = new Mock<IChipMatchQueries>();
            var listing = Listing.Create(ListingBuilder.New(photos: 1, chip: "981020000123456"), ListingBuilder.Now);
            typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, new byte[] { 0, 0, 0, 0, 0, 0, 0, 9 });
            store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now)]);
            store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
            store.Setup(s => s.GetSignalVersionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((long?)null);
            chip.Setup(c => c.HasLiveChipMatchAsync(listing.Id, It.IsAny<CancellationToken>())).ThrowsAsync(sentinelFailure);
            var time = new FakeTimeProvider(ListingBuilder.Now);
            var logger = new FakeLogger<ListingStatePublisher>();
            var publisher = new ListingStatePublisher(store.Object, writer.Object, chip.Object, Options.Create(new ChipMatchingOptions()), time, new MainMetrics(meters), logger);
            var task = publisher.PublishPendingAsync(Ct);
            for (var i = 0; i < 4; i++)
            {
                await Task.Yield();
                time.Advance(TimeSpan.FromSeconds(31));
            }

            await task;
            _logs.AddRange(logger.Collector.GetSnapshot());
        }

        // matches and dismissal: the database fails with a message that quotes the chip
        using (var meters = new TestMeterFactory())
        {
            var own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: "981020000123456");
            var queries = new Mock<IListingQueries>();
            queries.Setup(q => q.GetPublicAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(own));
            var chip = new Mock<IChipMatchQueries>();
            chip.Setup(c => c.FindForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(sentinelFailure);
            chip.Setup(c => c.IsLiveChipMatchAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(sentinelFailure);
            var dismissals = new Mock<IMatchDismissals>();
            dismissals.Setup(d => d.GetDismissedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
            var metrics = new MainMetrics(meters);
            var matchesLogger = new FakeLogger<GetListingMatchesHandler>();
            var chipLogger = new FakeLogger<GetChipMatchesHandler>();
            var dismissLogger = new FakeLogger<DismissMatchHandler>();
            var options = Options.Create(new ChipMatchingOptions());
            await new GetListingMatchesHandler(queries.Object, chip.Object, Mock.Of<IAiResultsReader>(), Mock.Of<IMatchSeen>(), Mock.Of<IMatchDismissals>(), MatchContactStubs.NoConfirmations(), MatchContactStubs.NoRequests(), Options.Create(new Main.Application.ContactRequests.ContactRequestsOptions()), options, Options.Create(new MatchDisplayOptions()), TimeProvider.System, metrics, matchesLogger)
                .HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct);
            await new GetChipMatchesHandler(queries.Object, chip.Object, Mock.Of<IMatchSeen>(), options, TimeProvider.System, metrics, chipLogger)
                .HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);
            await new DismissMatchHandler(queries.Object, chip.Object, dismissals.Object, MatchContactStubs.NoConfirmations(), Mock.Of<IAiResultsReader>(), new ChipFanOut(chip.Object, Mock.Of<IOutbox>(), Mock.Of<IAiSignals>(), options, metrics, new FakeLogger<ChipFanOut>()), Mock.Of<IUnitOfWork>(), Mock.Of<IListingStateSignal>(), TimeProvider.System, metrics, dismissLogger)
                .HandleAsync(ListingBuilder.AuthorId, own.Id, Guid.NewGuid(), Ct);
            _logs.AddRange(matchesLogger.Collector.GetSnapshot());
            _logs.AddRange(chipLogger.Collector.GetSnapshot());
            _logs.AddRange(dismissLogger.Collector.GetSnapshot());
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S2")]
    [Trait("AC", "FEAT-017/BR-6")]
    public async Task Logs_NeverContainTheChipItsCaseOrItsHash_InMessagesStateOrExceptions()
    {
        await RunFlowsAsync();

        _logs.ShouldNotBeEmpty();
        foreach (var record in _logs)
        {
            AssertNoChip(record.Message, $"message of event {record.Id.Id}");
            AssertNoChip(record.Exception?.ToString() ?? string.Empty, $"exception of event {record.Id.Id}");
            record.Exception.ShouldBeNull($"event {record.Id.Id} logs an exception object");
            foreach (var pair in record.StructuredState ?? [])
            {
                AssertNoChip(pair.Value ?? string.Empty, $"state {pair.Key} of event {record.Id.Id}");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S2")]
    public async Task Metrics_NeverCarryTheChipInATagValue()
    {
        await RunFlowsAsync();

        var tags = _tags.ToArray();
        tags.ShouldNotBeEmpty();
        foreach (var (instrument, tag, value) in tags)
        {
            AssertNoChip(value, $"tag {tag} of {instrument}");
        }

        tags.Where(t => t.Instrument == "main.chip.lookups").Select(t => t.Value).Distinct().ShouldBeSubsetOf(["match", "none", "failed"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public void PublicDetailAndTheListingState_NeverContainTheChip()
    {
        var listing = Listing.Create(ListingBuilder.New(photos: 1, chip: "SENTINEL981020000123"), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, new byte[] { 0, 0, 0, 0, 0, 0, 0, 9 });
        var row = ManageListingFixture.RowOf(listing);

        var publicJson = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(ListingViews.ForPublic(row)), JsonForTests.Options);
        var (state, _) = ListingStateDocumentBuilder.BuildWithReport(listing, 5, analysisHold: true, ListingBuilder.Now, null);
        var stateJson = JsonSerializer.Serialize(state, AiContractJson.Options);

        AssertNoChip(publicJson, "public detail");
        AssertNoChip(stateJson, "listing state document");
        publicJson.ShouldNotContain("chipNumber");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S7")]
    public void PublicShape_HasNoChipNumberForANonAuthor_ButTheAuthorHasIt()
    {
        var listing = Listing.Create(ListingBuilder.New(photos: 1, chip: "981020000123456"), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, new byte[] { 0, 0, 0, 0, 0, 0, 0, 9 });
        var row = ManageListingFixture.RowOf(listing);

        ListingResponseMapper.ToResponse(ListingViews.ForPublic(row)).ChipNumber.ShouldBeNull();
        ListingResponseMapper.ToResponse(ListingViews.ForAuthor(listing)).ChipNumber.ShouldBe("981020000123456");
        ListingResponseMapper.ToResponse(ListingViews.ForPublic(row)).HasChip.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public void MatchResponses_NeverHaveAChipMember()
    {
        foreach (var type in new[] { typeof(MatchCardResponse), typeof(ChipMatchesResponse), typeof(ListingMatchesResponse) })
        {
            foreach (var property in type.GetProperties())
            {
                property.Name.ShouldNotContain("ChipNumber");
                property.Name.ShouldNotBe("Chip");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S4")]
    public void NoPortMethodReturnsATypeWithAChipNumberMember()
    {
        foreach (var method in typeof(IChipMatchQueries).GetMethods())
        {
            foreach (var type in TypesOf(method.ReturnType))
            {
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    property.Name.ShouldNotContain("ChipNumber", Case.Insensitive, $"{method.Name} returns {type.Name}");
                    property.Name.ShouldNotBe("Key");
                    property.Name.ShouldNotBe("Chip");
                }
            }
        }
    }

    private static IEnumerable<Type> TypesOf(Type type, HashSet<Type>? seen = null)
    {
        seen ??= [];
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments().SelectMany(argument => TypesOf(argument, seen)).ToList())
            {
                yield return argument;
            }

            yield break;
        }

        if (type.Namespace?.StartsWith("Main.", StringComparison.Ordinal) == true && seen.Add(type))
        {
            yield return type;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                foreach (var inner in TypesOf(property.PropertyType, seen).ToList())
                {
                    yield return inner;
                }
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    [Trait("AC", "FEAT-017/US-7/S4")]
    public void NoEndpointTakesAChipFromTheRouteOrQuery_AndOnlyChipMatchesHasChipInItsRoute()
    {
        using var app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
        });
        app.MapMainEndpoints();

        var endpoints = TestApp.Endpoints(app).Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)).ToList();

        endpoints.Where(e => e.RoutePattern.RawText!.Contains("chip", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.RoutePattern.RawText).ShouldBe(["/api/listings/{id:guid}/chip-matches"]);
        foreach (var endpoint in endpoints)
        {
            endpoint.RoutePattern.Parameters.ShouldAllBe(p => !p.Name.Contains("chip", StringComparison.OrdinalIgnoreCase));
            var method = endpoint.Metadata.GetMetadata<MethodInfo>();
            method.ShouldNotBeNull();
            method.GetParameters().ShouldAllBe(p => p.Name == null || !p.Name.Contains("chip", StringComparison.OrdinalIgnoreCase), endpoint.RoutePattern.RawText);
        }
    }
}
