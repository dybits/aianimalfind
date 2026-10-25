namespace AIAnimalFind.Web.Places;

/// <summary>
/// The address-search log events (EventIds 7601-7604). The templates take fixed words and status codes only: never the query, a place
/// name, a coordinate, an account or an address (the query is personal data; design section 8).
/// </summary>
internal static partial class PlaceSearchLog
{
    [LoggerMessage(EventId = 7601, Level = LogLevel.Warning, Message = "The address service did not answer: reason {Reason}, status {StatusCode}.")]
    public static partial void UpstreamFailed(ILogger logger, string reason, int? statusCode);

    [LoggerMessage(EventId = 7602, Level = LogLevel.Debug, Message = "The address service gate was busy; the search was refused.")]
    public static partial void GateBusy(ILogger logger);

    [LoggerMessage(EventId = 7603, Level = LogLevel.Warning, Message = "The address service refused us with status {StatusCode}; no request is sent for {BackOffSeconds} seconds.")]
    public static partial void UpstreamRefused(ILogger logger, int statusCode, int backOffSeconds);

    [LoggerMessage(EventId = 7604, Level = LogLevel.Debug, Message = "The address cache was full; {Removed} entries were removed.")]
    public static partial void CacheEvicted(ILogger logger, int removed);
}
