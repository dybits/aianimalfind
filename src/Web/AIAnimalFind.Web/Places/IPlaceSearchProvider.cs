namespace AIAnimalFind.Web.Places;

/// <summary>
/// The geocoder behind the address search (ADR-0019). Nominatim today; a paid or self-hosted service tomorrow, without a change to the
/// service, the endpoint or the pages. The implementation never throws for a service failure: it returns the outcome.
/// </summary>
internal interface IPlaceSearchProvider
{
    /// <summary>Looks up at most five places for an address or place name.</summary>
    /// <param name="query">The already validated and normalised text.</param>
    /// <param name="budget">The longest the call may take; running out gives <see cref="ProviderOutcomeKind.Unavailable"/> with reason <c>timeout</c>.</param>
    /// <param name="cancellationToken">The caller's token (the visitor left): cancelling throws <see cref="OperationCanceledException"/>.</param>
    Task<ProviderResult> SearchAsync(string query, TimeSpan budget, CancellationToken cancellationToken);
}
