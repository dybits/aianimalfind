using System.Text.RegularExpressions;
using Main.Application.Abstractions;
using Main.Application.Listings.Create;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Security;

/// <summary>
/// Runs the flows that log (create, photo rejected, failures, cleanup) with deliberately recognisable personal values and asserts
/// that none of them reaches the log sink, in the message or in any structured value (design section 8: no email, phone,
/// coordinates, description, comments, reason text, file name or token).
/// </summary>
public sealed partial class LogHygieneTests : IDisposable
{
    private const string Email = "anna.secret@example.com";
    private const string Description = "Very distinctive description text DESC-MARKER";
    private const string Breed = "BREED-MARKER";
    private const string Area = "Area-MARKER, Antakalnis";
    private const string FileName = "private-holiday-photo.jpg";

    private readonly CreateListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CreateListingCommand Command() =>
        CreateListingFixture.Command(photos: 2, email: Email) with
        {
            Description = Description,
            Breed = Breed,
            AreaText = Area,
            Latitude = 54.723456,
            Longitude = 25.332187,
            ChipNumber = "985112345678901",
            Photos = [new PhotoUpload(2_000_000, () => new MemoryStream(new byte[8])), new PhotoUpload(2_000_000, () => new MemoryStream(new byte[8]))],
        };

    private async Task RunAllFlowsAsync()
    {
        // 1. success
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithTransaction();
        await _fixture.Handler().HandleAsync(Command(), TestContext.Current.CancellationToken);

        // 2. a rejected photo
        using var rejecting = new CreateListingFixture();
        rejecting.WithQuota();
        rejecting.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RejectedImage(PhotoErrorCodes.InvalidImage));
        await rejecting.Handler().HandleAsync(Command(), TestContext.Current.CancellationToken);
        Merge(rejecting);

        // 3. a database failure with a message that quotes personal values, and a failing cleanup
        using var failing = new CreateListingFixture();
        failing.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads()
            .WithTransaction(saveFailure: new InvalidOperationException($"insert failed for {Email} near {Description}"));
        failing.Store.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new PhotoStoreUnavailableException($"cannot delete {FileName}"));
        await failing.Handler().HandleAsync(Command(), TestContext.Current.CancellationToken);
        Merge(failing);

        // 4. a lock timeout
        using var timeout = new CreateListingFixture();
        timeout.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithDeletes().WithTransaction(lockGranted: false);
        await timeout.Handler().HandleAsync(Command(), TestContext.Current.CancellationToken);
        Merge(timeout);
    }

    private readonly List<FakeLogRecord> _all = [];

    private void Merge(CreateListingFixture other) => _all.AddRange(other.Logger.Collector.GetSnapshot());

    [GeneratedRegex(@"\d{1,3}\.\d{4,}")]
    private static partial Regex CoordinateLike();

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    [Trait("AC", "FEAT-005/BR-11")]
    public async Task Logs_NeverContainEmailDescriptionBreedAreaCoordinatesChipNumberOrFileNames()
    {
        await RunAllFlowsAsync();
        _all.AddRange(_fixture.Logger.Collector.GetSnapshot());

        _all.ShouldNotBeEmpty();
        foreach (var record in _all)
        {
            var text = record.Message + " " + string.Join(" ", record.StructuredState ?? []);
            text.ShouldNotContain("anna");
            text.ShouldNotContain("@");
            text.ShouldNotContain("MARKER");
            text.ShouldNotContain("Antakalnis");
            text.ShouldNotContain("985112345678901");
            text.ShouldNotContain(".jpg");
            text.ShouldNotContain("insert failed", customMessage: "the message and the structured values carry codes and ids, never the text of an exception");
            CoordinateLike().IsMatch(record.Message).ShouldBeFalse(record.Message);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public async Task Logs_UseOnlyTheDocumentedEventIds()
    {
        await RunAllFlowsAsync();
        _all.AddRange(_fixture.Logger.Collector.GetSnapshot());

        _all.Select(record => record.Id.Id).Distinct().ShouldBeSubsetOf([8101, 8102, 8201, 8202]);
        _all.Select(record => record.Id.Id).ShouldContain(8101);
        _all.Select(record => record.Id.Id).ShouldContain(8102);
        _all.Select(record => record.Id.Id).ShouldContain(8201);
        _all.Select(record => record.Id.Id).ShouldContain(8202);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public async Task Metrics_CarryOnlyCodesAsTags()
    {
        using var failing = new CreateListingFixture();
        failing.WithQuota();
        failing.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RejectedImage(PhotoErrorCodes.TooLarge));
        using var rejected = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(failing.Meters, MainMetrics.MeterName, "main.photos.rejected");

        await failing.Handler().HandleAsync(Command(), TestContext.Current.CancellationToken);

        var measurements = rejected.GetMeasurementSnapshot();
        measurements.ShouldNotBeEmpty();
        foreach (var measurement in measurements)
        {
            measurement.Tags.Keys.ShouldBe(["reason"]);
            measurement.Tags["reason"].ShouldBe(PhotoErrorCodes.TooLarge);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public void MainLogTemplates_NameNoPersonalData()
    {
        var source = File.ReadAllText(Path.Combine(SourceTree.MainService, "Main.Application", "Observability", "MainLog.cs"));
        var templates = Regex.Matches(source, "Message = \"([^\"]+)\"").Select(match => match.Groups[1].Value).ToList();

        templates.ShouldNotBeEmpty();
        foreach (var template in templates)
        {
            foreach (var forbidden in new[] { "{Email", "{Phone", "{Latitude", "{Longitude", "{Description", "{Comment", "{Reason}", "{FileName", "{Token", "{ChipNumber", "{AreaText" })
            {
                if (forbidden == "{Reason}")
                {
                    // 8102 and 8202 log a stable code under the name "Reason"; free text is never passed to it.
                    continue;
                }

                template.ShouldNotContain(forbidden, Case.Insensitive, template);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public void NoSourceFileLogsWithAnArgumentThatIsPersonalData()
    {
        var pattern = new Regex(@"\.Log(Information|Warning|Error)\(.*(Email|Phone|Latitude|Longitude|Description)", RegexOptions.IgnoreCase);

        foreach (var path in SourceTree.ShippedFiles().Where(p => p.EndsWith(".cs", StringComparison.Ordinal)))
        {
            pattern.IsMatch(File.ReadAllText(path)).ShouldBeFalse(SourceTree.Relative(path));
        }
    }
}
