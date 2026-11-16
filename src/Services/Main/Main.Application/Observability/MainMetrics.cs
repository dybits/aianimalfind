using System.Diagnostics.Metrics;

namespace Main.Application.Observability;

/// <summary>
/// The metrics of the Main service (meter <c>AIAnimalFind.Main</c>, design section 8). Tags carry codes only (a listing type, a
/// rejection reason, a policy name), never an id, an email or a coordinate.
/// </summary>
public sealed class MainMetrics
{
    /// <summary>The meter name.</summary>
    public const string MeterName = "AIAnimalFind.Main";

    private readonly Counter<long> _listingsCreated;
    private readonly Counter<long> _photosRejected;
    private readonly Histogram<double> _photoProcessingDuration;
    private readonly Counter<long> _rateLimitRejected;
    private readonly Histogram<double> _searchDuration;
    private readonly Counter<long> _moderationActions;
    private readonly Counter<long> _reportsFiled;
    private readonly Counter<long> _aiTextSent;
    private readonly Counter<long> _aiTextEmpty;
    private readonly Counter<long> _aiTextRemoved;

    public MainMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(MeterName);
        _listingsCreated = meter.CreateCounter<long>("main.listings.created", unit: "{listing}", description: "Listings created, by type.");
        _photosRejected = meter.CreateCounter<long>("main.photos.rejected", unit: "{photo}", description: "Photos rejected, by reason code.");
        _photoProcessingDuration = meter.CreateHistogram<double>("main.photos.processing.duration", unit: "ms", description: "Time to validate and re-encode one photo.");
        _rateLimitRejected = meter.CreateCounter<long>("main.ratelimit.rejected", unit: "{request}", description: "Requests answered 429, by policy.");
        _searchDuration = meter.CreateHistogram<double>("main.search.duration", unit: "ms", description: "Time to validate and answer one listing search.");
        _moderationActions = meter.CreateCounter<long>("main.moderation.actions", unit: "{action}", description: "Moderator actions, by action.");
        _reportsFiled = meter.CreateCounter<long>("main.reports.filed", unit: "{report}", description: "Listing reports filed.");
        _aiTextSent = meter.CreateCounter<long>("main.ai_text.sent", unit: "{field}", description: "Author text fields written into a listing state document, by field code.");
        _aiTextEmpty = meter.CreateCounter<long>("main.ai_text.empty_after_cleaning", unit: "{field}", description: "Author text fields with nothing left after contact removal, by field code.");
        _aiTextRemoved = meter.CreateCounter<long>("main.ai_text.removed", unit: "{item}", description: "E-mails, phones, links and handles cut out of the author text, by category.");
    }

    public void ListingCreated(string type) => _listingsCreated.Add(1, new KeyValuePair<string, object?>("type", type));

    public void PhotoRejected(string reason) => _photosRejected.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void PhotoProcessed(TimeSpan duration) => _photoProcessingDuration.Record(duration.TotalMilliseconds);

    public void RateLimitRejected(string policy) => _rateLimitRejected.Add(1, new KeyValuePair<string, object?>("policy", policy));

    public void SearchCompleted(TimeSpan duration) => _searchDuration.Record(duration.TotalMilliseconds);

    public void ModerationActionDone(string action) => _moderationActions.Add(1, new KeyValuePair<string, object?>("action", action));

    public void ReportFiled() => _reportsFiled.Add(1);

    public void AuthorTextSent(string field) => _aiTextSent.Add(1, new KeyValuePair<string, object?>("field", field));

    public void AuthorTextEmptyAfterCleaning(string field) => _aiTextEmpty.Add(1, new KeyValuePair<string, object?>("field", field));

    public void AuthorTextRemoved(string category, int count)
    {
        if (count > 0)
        {
            _aiTextRemoved.Add(count, new KeyValuePair<string, object?>("category", category));
        }
    }
}
