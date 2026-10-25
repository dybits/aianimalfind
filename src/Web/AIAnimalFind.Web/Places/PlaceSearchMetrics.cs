using System.Diagnostics.Metrics;

namespace AIAnimalFind.Web.Places;

/// <summary>The address-search meters of the <c>AIAnimalFind.Web</c> meter (design section 8). Tags carry fixed words only, never text of a query.</summary>
internal sealed class PlaceSearchMetrics : IDisposable
{
    public const string MeterName = "AIAnimalFind.Web";
    public const string RequestsName = "web.place_search.requests";
    public const string UpstreamDurationName = "web.place_search.upstream.duration";

    private readonly Meter _meter;

    public PlaceSearchMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        _meter = meterFactory.Create(MeterName);
        Requests = _meter.CreateCounter<long>(RequestsName, unit: "{request}", description: "Address searches by outcome.");
        UpstreamDuration = _meter.CreateHistogram<double>(UpstreamDurationName, unit: "ms", description: "Duration of calls to the geocoder.");
    }

    /// <summary>Searches by <c>outcome</c>: cache-hit, upstream-ok, upstream-empty, rate-limited, busy, unavailable, invalid.</summary>
    public Counter<long> Requests { get; }

    /// <summary>Milliseconds of one call to the geocoder (any outcome).</summary>
    public Histogram<double> UpstreamDuration { get; }

    public void Count(string outcome) => Requests.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Dispose() => _meter.Dispose();
}
