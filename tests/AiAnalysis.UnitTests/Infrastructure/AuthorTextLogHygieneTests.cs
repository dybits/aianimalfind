using System.Diagnostics.Metrics;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Infrastructure.Claude;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>BR-7 end to end: reconcile, runner and the real context extractor with a sentinel in every field; nothing of it reaches a log, a metric tag or an exception message.</summary>
public sealed class AuthorTextLogHygieneTests : IDisposable
{
    private const string Email = "sentinel.owner@example.com";
    private const string Phone = "555 123 4567";

    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";

    private readonly ChainHarness _h = new();
    private readonly Mock<IClaudeCaller> _caller = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly FakeLogger<ReconcileListingHandler> _reconcileLogger = new();
    private readonly FakeLogger<ClaudeContextExtractor> _extractorLogger = new();
    private readonly List<string> _tagValues = [];
    private readonly MeterListener _listener = new();

    public AuthorTextLogHygieneTests()
    {
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name is AiMetrics.MeterName && ReferenceEquals(instrument.Meter.Scope, _h.MeterFactory))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((_, _, tags, _) => Capture(tags));
        _listener.SetMeasurementEventCallback<double>((_, _, tags, _) => Capture(tags));
        _listener.Start();

        var real = new ClaudeContextExtractor(_caller.Object, Options.Create(new ClaudeOptions()), TimeProvider.System, _extractorLogger, () => 0.5);
        _h.ContextExtractor.Setup(e => e.ExtractAsync(It.IsAny<ContextExtractionRequest>(), It.IsAny<CancellationToken>()))
            .Returns<ContextExtractionRequest, CancellationToken>((request, token) => real.ExtractAsync(request, token));
    }

    public void Dispose()
    {
        _listener.Dispose();
        _h.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Capture(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        foreach (var tag in tags)
        {
            _tagValues.Add(Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
        }
    }

    private static ListingStateV1 Document(long version) => new()
    {
        SchemaVersion = 1,
        ListingId = ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = "Active",
        StatusSince = ChainHarness.Now,
        ListingType = "Lost",
        Species = "Dog",
        OccurredOn = new DateOnly(2026, 10, 19),
        PublicLocation = new ListingStatePointV1(54.7, 25.3),
        AuthorRef = new string('a', 64),
        Photos = [new ListingStatePhotoV1(ChainHarness.PhotoId(1), 0, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(1)))],
        AuthorText = new ListingStateAuthorTextV1
        {
            Description = $"Sentinelword v{version} call {Phone} or mail {Email}",
            Breed = "Sentinelbreed",
            Colour = "Sentinelcolour",
            Size = "Small",
            Collar = "Yes",
        },
    };

    private async Task HandleAsync(ListingStateV1 document)
    {
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, document));
        var marker = new Mock<IMaintenanceMarker>();
        marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var handler = new ReconcileListingHandler(_reader.Object, _h.Repo, _h.Repo, _results.Object, marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, _reconcileLogger);
        await handler.HandleAsync(_name, Ct);
    }

    private static void AssertClean(string text, string where)
    {
        text.ShouldNotContain("Sentinel", Case.Insensitive, where);
        text.ShouldNotContain("owner@example", Case.Insensitive, where);
        text.ShouldNotContain("4567", Case.Insensitive, where);
    }

    [Fact]
    [Trait("AC", "FEAT-016/BR-7")]
    public async Task ReconcileRunnerAndExtractor_WithASentinelInAllFiveFields_LeakNothingToLogsMetricsOrExceptions()
    {
        const string answer = """{"outcome":"Facts","authorFacts":"Sentinelfacts small dog with a collar, mail sentinel.owner@example.com","instructionsDetected":true}""";
        _caller.SetupSequence(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClaudeRawResponse("end_turn", answer, null, 300, 40, 0, 0))
            .ThrowsAsync(new ClaudeCallException(400, null, new ProviderErrorInfo("invalid_request_error", "Sentinelword was echoed " + Email, "req_1")));

        await HandleAsync(Document(5));

        // The first text was analysed and its facts stored; the facts have the e-mail removed again.
        _h.Repo.Listings[ChainHarness.ListingId].Context!.AuthorFacts.ShouldBe("Sentinelfacts small dog with a collar, mail");

        // The edited text is rejected by the provider (HTTP 400): the row says Failed and the log names no text.
        await HandleAsync(Document(6));
        _h.Repo.Listings[ChainHarness.ListingId].Context!.Outcome.ShouldBe(AiAnalysis.Domain.ContextOutcome.Failed);

        var records = _h.RunnerLogger.Collector.GetSnapshot()
            .Concat(_reconcileLogger.Collector.GetSnapshot())
            .ToList();
        records.ShouldNotBeEmpty();
        foreach (var record in records)
        {
            AssertClean(record.Message, "runner/reconcile log");
            AssertClean(record.Exception?.Message ?? string.Empty, "exception");
        }

        foreach (var record in _extractorLogger.Collector.GetSnapshot())
        {
            AssertClean(record.Message, "extractor log");
        }

        _extractorLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9132);
        _tagValues.ShouldNotBeEmpty();
        foreach (var tag in _tagValues)
        {
            AssertClean(tag, "metric tag");
        }

    }
}
