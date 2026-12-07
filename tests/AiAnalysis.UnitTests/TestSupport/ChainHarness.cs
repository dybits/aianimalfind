using System.Diagnostics.Metrics;
using AiAnalysis.Application;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Guards;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Projection;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AiAnalysis.UnitTests.TestSupport;

internal sealed class TestMeterFactory : IMeterFactory
{
    private readonly List<Meter> _meters = [];

    public Meter Create(MeterOptions options)
    {
        var meter = new Meter(options.Name, options.Version, options.Tags, scope: this);
        _meters.Add(meter);
        return meter;
    }

    public void Dispose()
    {
        foreach (var meter in _meters)
        {
            meter.Dispose();
        }
    }
}

/// <summary>The chain runner with an in-memory database and mocked provider ports: the call counts of the story are asserted on the mocks.</summary>
internal sealed class ChainHarness : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 10, 20, 10, 0, 0, TimeSpan.Zero);
    public static readonly Guid ListingId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestMeterFactory _meters = new();

    /// <summary>The meter factory the harness metrics are created from (to collect measurements in a test).</summary>
    public TestMeterFactory Meters => _meters;
    private readonly Queue<ExtractionResult> _script = new();
    private readonly Queue<ContextExtractionResult> _contextScript = new();

    public ChainHarness(bool keyPresent = true, bool enabled = true)
    {
        Ai = new AiOptions { Enabled = enabled };
        Key = new AnthropicKeyOptions { ApiKey = keyPresent ? "a-test-key" : "UNSET" };

        Extractor.SetupGet(e => e.PromptVersion).Returns("prompt-1");
        Extractor.SetupGet(e => e.ModelId).Returns("model-1");
        Extractor.Setup(e => e.ExtractAsync(It.IsAny<ExtractionRequest>(), It.IsAny<CancellationToken>()))
            .Returns<ExtractionRequest, CancellationToken>((request, _) =>
            {
                Requests.Add(request);
                return Task.FromResult(_script.Count > 0 ? _script.Dequeue() : ExtractionResult.Succeeded(Outputs.Animal("grey"), Usage));
            });

        ContextExtractor.SetupGet(e => e.PromptVersion).Returns("context-1");
        ContextExtractor.SetupGet(e => e.ModelId).Returns("context-model-1");
        ContextExtractor.Setup(e => e.ExtractAsync(It.IsAny<ContextExtractionRequest>(), It.IsAny<CancellationToken>()))
            .Returns<ContextExtractionRequest, CancellationToken>((request, _) =>
            {
                ContextRequests.Add(request);
                return Task.FromResult(_contextScript.Count > 0 ? _contextScript.Dequeue() : ContextExtractionResult.WithFacts(DefaultFacts, Usage));
            });

        Embeddings.SetupGet(e => e.ModelId).Returns("embedding-1");
        Embeddings.SetupGet(e => e.Dimensions).Returns(ListingEmbedding.Dimensions);
        Embeddings.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((text, _) =>
            {
                EmbeddedTexts.Add(text);
                return Task.FromResult(new float[ListingEmbedding.Dimensions]);
            });

        Photos.Setup(p => p.ReadAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([1, 2, 3]);
        Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((document, _) => Written.Add(document))
            .Returns(Task.CompletedTask);
        Marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<DateTimeOffset, CancellationToken>((due, _) => MarkerDue.Add(due))
            .Returns(Task.CompletedTask);

        StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string?, CancellationToken>((name, etag, _) => RemovedTombstones.Add((name, etag)))
            .ReturnsAsync(StateDeleteResult.Deleted);

        Metrics = new AiMetrics(_meters);
        MatchRepo = new FakeMatchRepository(Repo);
        Projector = new ResultProjector(Results.Object, MatchRepo, Options.Create(Matching), Time, Metrics, ProjectorLogger);
        Eraser = EraserFor(Results.Object);
        ErasureGuard = new ErasureGuard(StateReader.Object, Eraser, Metrics, ErasureGuardLogger);
        Matcher = new MatchingRunner(MatchQuery, MatchRepo, TraitSource, Embeddings.Object, Options.Create(Matching), Time, Metrics, MatcherLogger);
        Availability = new AiAvailability(Options.Create(Ai), Options.Create(Key), AvailabilityLogger);
        Guard = new UsageGuard(Availability, Repo, Options.Create(Ai), Time, Metrics);
        Runner = new AnalysisChainRunner(
            Repo,
            Repo,
            Extractor.Object,
            ContextExtractor.Object,
            Embeddings.Object,
            Photos.Object,
            Guard,
            Availability,
            Projector,
            ErasureGuard,
            Matcher,
            Marker.Object,
            Options.Create(Ai),
            Time,
            Metrics,
            RunnerLogger);
    }

    /// <summary>What the context extractor answers when no answer was scripted.</summary>
    public const string DefaultFacts = "brown dog, torn left ear";

    public static StepUsage Usage { get; } = new(100, 50, 0, 0, 35);

    public AiOptions Ai { get; }

    public AnthropicKeyOptions Key { get; }

    public FakeAiRepository Repo { get; } = new();

    public FakeMatchRepository MatchRepo { get; }

    public FakeMatchQuery MatchQuery { get; } = new();

    public FakeMatchTraitSource TraitSource { get; } = new();

    /// <summary>The pre-FEAT-032 scale (0.30 / 0.90): the runner tests use hand-made cosine distances that were written for it.</summary>
    public MatchingOptions Matching { get; } = new() { SimilarityFloor = 0.30, SimilarityCeiling = 0.90 };

    public ResultProjector Projector { get; }

    public MatchingRunner Matcher { get; }

    public FakeLogger<ResultProjector> ProjectorLogger { get; } = new();

    public FakeLogger<MatchingRunner> MatcherLogger { get; } = new();

    public FakeTimeProvider Time { get; } = new(Now);

    public Mock<ITraitExtractor> Extractor { get; } = new();

    public Mock<IAuthorContextExtractor> ContextExtractor { get; } = new();

    public Mock<ITextEmbeddingProvider> Embeddings { get; } = new();

    public Mock<IPhotoReader> Photos { get; } = new();

    public Mock<IAiResultsWriter> Results { get; } = new();

    public Mock<IMaintenanceMarker> Marker { get; } = new();

    /// <summary>The state blob reader of the late-result guard; it answers <see cref="StateExistence.Present"/> unless a test says otherwise.</summary>
    public Mock<IListingStateReader> StateReader { get; } = new();

    public Mock<IListingStateRemover> StateRemover { get; } = new();

    /// <summary>The tombstones the remover was asked to delete (name, ETag).</summary>
    public List<(string Name, string? ETag)> RemovedTombstones { get; } = [];

    public ListingEraser Eraser { get; }

    public ErasureGuard ErasureGuard { get; }

    public FakeLogger<ErasureGuard> ErasureGuardLogger { get; } = new();

    public FakeLogger<ListingEraser> EraserLogger { get; } = new();

    /// <summary>An eraser that writes to the given results port (tests that watch their own mock) but shares the harness repositories and projector.</summary>
    public ListingEraser EraserFor(IAiResultsWriter results) =>
        new(Repo, MatchRepo, results, Projector, StateRemover.Object, Metrics, EraserLogger);

    public FakeLogger<AiAvailability> AvailabilityLogger { get; } = new();

    public FakeLogger<AnalysisChainRunner> RunnerLogger { get; } = new();

    public AiMetrics Metrics { get; }

    public IMeterFactory MeterFactory => _meters;

    public AiAvailability Availability { get; }

    public UsageGuard Guard { get; }

    public AnalysisChainRunner Runner { get; }

    public List<ExtractionRequest> Requests { get; } = [];

    public List<string> EmbeddedTexts { get; } = [];

    public List<ListingMatchesV1> Written { get; } = [];

    public List<DateTimeOffset> MarkerDue { get; } = [];

    public List<ContextExtractionRequest> ContextRequests { get; } = [];

    /// <summary>The photo calls only; the context calls are <see cref="ContextRequests"/>.</summary>
    public int Calls => Requests.Count;

    public void Dispose()
    {
        Metrics.Dispose();
        _meters.Dispose();
    }

    /// <summary>The model answers in this order (a missing answer is a grey animal).</summary>
    public ChainHarness Script(params ExtractionResult[] results)
    {
        foreach (var result in results)
        {
            _script.Enqueue(result);
        }

        return this;
    }

    /// <summary>The context extractor answers in this order (a missing answer is <see cref="DefaultFacts"/>).</summary>
    public ChainHarness ScriptContext(params ContextExtractionResult[] results)
    {
        foreach (var result in results)
        {
            _contextScript.Enqueue(result);
        }

        return this;
    }

    public static Guid PhotoId(int number) => Guid.Parse($"00000000-0000-0000-0000-{number:D12}");

    /// <summary>An Active listing with <paramref name="photos"/> photos in the repository, as the reconcile step leaves it.</summary>
    public AiListing SeedListing(int photos = 3, byte author = 7, long version = 1)
    {
        var listing = AiListing.Create(ListingId);
        listing.ApplyState(version, AiListingStatus.Active, Now.AddDays(-1), ListingKind.Lost, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), Enumerable.Repeat(author, 32).ToArray());
        listing.SyncPhotos([.. Enumerable.Range(1, photos).Select(number => (PhotoId(number), number - 1))]);
        listing.EnsureWork();
        Repo.Seed(listing, version);
        return listing;
    }

    /// <summary>The listing after a new state document: the photo ids to keep (in order), the version raised.</summary>
    public AiListing ChangePhotos(AiListing listing, long version, params int[] keep)
    {
        listing.ApplyState(version, AiListingStatus.Active, listing.StatusSince, listing.ListingType, listing.Species, listing.OccurredOn, listing.Location, listing.AuthorRef);
        var sync = listing.SyncPhotos([.. keep.Select((number, position) => (PhotoId(number), position))]);
        var removed = sync.Removed.Select(photo => photo.PhotoId).ToHashSet();
        Repo.Steps.RemoveAll(step => removed.Contains(step.PhotoId));
        Repo.RequestVersionAsync(listing.ListingId, version, CancellationToken.None).GetAwaiter().GetResult();
        return listing;
    }

    public Task RunAsync() => Runner.RunAsync(ListingId, TestContext.Current.CancellationToken);
}

internal static class Outputs
{
    public static StepOutput Animal(string colour, double confidence = 0.9, string? description = null, SpeciesKind species = SpeciesKind.Dog) => new(
        StepOutcome.Animal,
        SameAnimalVerdict.NotApplicable,
        0,
        new TraitSet(new TraitValue<SpeciesKind>(species, confidence), null, [new TraitValue<string>(colour, confidence)], null, null, null, null, description ?? $"A {colour} animal."));

    public static StepOutput Addition(SameAnimalVerdict verdict, double verdictConfidence, string? colour = null, string? description = null) => new(
        StepOutcome.Animal,
        verdict,
        verdictConfidence,
        new TraitSet(null, null, colour is null ? [] : [new TraitValue<string>(colour, 0.9)], null, null, null, null, description));

    public static ExtractionResult Ok(StepOutput output) => ExtractionResult.Succeeded(output, ChainHarness.Usage);
}
