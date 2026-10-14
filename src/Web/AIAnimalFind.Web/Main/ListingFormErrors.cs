namespace AIAnimalFind.Web.Main;

/// <summary>
/// What the listing form shows after a refusal, by Web's own text only: messages per field (the photos field may have several), a
/// summary for what belongs to no field, the note that the files must be chosen again, and the wait of a throttled call.
/// </summary>
/// <param name="Fields">Field name to messages (the field names are the camelCase names of Main's form).</param>
/// <param name="Summary">Messages that belong to no field.</param>
/// <param name="ReselectPhotos">True after a server-side refusal of a request that carried photos: a browser cannot refill a file input.</param>
/// <param name="RetryAfter">The wait of a throttled request.</param>
public sealed record ListingFormErrors(
    IReadOnlyDictionary<string, string[]> Fields,
    IReadOnlyList<string> Summary,
    bool ReselectPhotos = false,
    TimeSpan? RetryAfter = null)
{
    public static readonly ListingFormErrors None = new(new Dictionary<string, string[]>(), []);

    public bool Any => Fields.Count > 0 || Summary.Count > 0;

    /// <summary>The first message of a field, or <see langword="null"/>.</summary>
    public string? First(string field) => Fields.TryGetValue(field, out var messages) && messages.Length > 0 ? messages[0] : null;

    public static ListingFormErrors OfSummary(string message, bool reselectPhotos = false, TimeSpan? retryAfter = null) =>
        new(new Dictionary<string, string[]>(), [message], reselectPhotos, retryAfter);
}
