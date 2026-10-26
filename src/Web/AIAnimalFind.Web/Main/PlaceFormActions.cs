using System.Globalization;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Places;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// What a place action of the listing form (no JavaScript) leaves on the page: the suggestions to choose from, a result text, or a field
/// error. <see cref="Handled"/> is false when the post was a normal submit.
/// </summary>
internal sealed record PlaceActionOutcome(bool Handled, IReadOnlyList<PlaceSuggestion> Suggestions, string? Message, ListingFormErrors? Errors)
{
    public static readonly PlaceActionOutcome NotAPlaceAction = new(false, [], null, null);
}

/// <summary>
/// The "Search" and "Use this place" buttons of the listing form without JavaScript (ADR-0019): the post is urlencoded (no photos are
/// sent), the page is rendered again with every other value kept. Search asks <see cref="IPlaceSearchService"/> (the same limits and cache as
/// the JSON endpoint); Use copies the chosen point into the fields after the same checks that a typed point gets.
/// </summary>
internal static class PlaceFormActions
{
    public const string Search = "search";
    public const string Use = "use";

    /// <summary>True when the post was made by one of the place buttons.</summary>
    public static bool IsPlaceAction(ListingFormInput input) =>
        string.Equals(input.PlaceAction, Search, StringComparison.Ordinal) || string.Equals(input.PlaceAction, Use, StringComparison.Ordinal);

    public static async Task<PlaceActionOutcome> RunAsync(ListingFormInput input, IPlaceSearchService search, HttpContext http, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(http);

        if (!IsPlaceAction(input))
        {
            return PlaceActionOutcome.NotAPlaceAction;
        }

        return string.Equals(input.PlaceAction, Search, StringComparison.Ordinal)
            ? await SearchAsync(input, search, http, cancellationToken)
            : UseChoice(input);
    }

    private static Task<PlaceActionOutcome> SearchAsync(ListingFormInput input, IPlaceSearchService search, HttpContext http, CancellationToken cancellationToken) =>
        SearchAddressAsync(input.PlaceQuery, search, http, cancellationToken);

    /// <summary>
    /// One address search for a form post: the same service, limits and cache as the JSON endpoint. Used by the listing forms and by the search
    /// page ("place-search" form). The caller must be signed in (the key is the account id); the pages check that first.
    /// </summary>
    public static async Task<PlaceActionOutcome> SearchAddressAsync(string? query, IPlaceSearchService search, HttpContext http, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(http);

        var result = await search.SearchAsync(query, PlaceCaller.KeyOf(http), cancellationToken);

        return result.Status switch
        {
            PlaceSearchStatus.Found when result.Items.Count == 0 => Handled(message: UiText.PlaceSearchNoResults),
            PlaceSearchStatus.Found => Handled(suggestions: result.Items, message: UiText.PickerChooseText),
            PlaceSearchStatus.Invalid => Handled(errors: new ListingFormErrors(
                new Dictionary<string, string[]> { ["placeQuery"] = [UiText.PlaceQueryProblem(result.Problem)] }, [])),
            PlaceSearchStatus.RateLimited => Handled(message: UiText.PlaceSearchThrottled),
            _ => Handled(message: UiText.PlaceSearchUnavailable),
        };
    }

    /// <summary>
    /// Copies the chosen point into the fields. The radio value is user input like any other: it must parse, the point must be in range
    /// and the name is cleaned again; anything else is ignored and nothing changes. An empty name never overwrites the area text.
    /// </summary>
    private static PlaceActionOutcome UseChoice(ListingFormInput input)
    {
        if (!TryParseChoice(input.PlaceChoice, out var latitude, out var longitude, out var shortName))
        {
            return Handled(message: UiText.PickerChooseText);
        }

        input.Latitude = latitude.ToString("0.#####", CultureInfo.InvariantCulture);
        input.Longitude = longitude.ToString("0.#####", CultureInfo.InvariantCulture);
        if (shortName.Length > 0)
        {
            input.AreaText = shortName;
        }

        return Handled(message: UiText.PickerChosenText);
    }

    /// <summary>Parses <c>latitude;longitude;shortName</c>; the name may be empty and may itself contain semicolons.</summary>
    internal static bool TryParseChoice(string? value, out double latitude, out double longitude, out string shortName)
    {
        latitude = 0;
        longitude = 0;
        shortName = string.Empty;

        var parts = value?.Split(';', 3);
        if (parts is not { Length: 3 }
            || !TryCoordinate(parts[0], 90, out latitude)
            || !TryCoordinate(parts[1], 180, out longitude))
        {
            return false;
        }

        shortName = UnsafeText.HasUnsafeCharacters(parts[2], allowLineBreaks: false) ? string.Empty : PlaceText.ShortName(parts[2]);
        return true;
    }

    private static bool TryCoordinate(string text, double limit, out double value)
    {
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && Math.Abs(value) <= limit)
        {
            value = Math.Round(value, 5, MidpointRounding.AwayFromZero) + 0.0;
            return true;
        }

        return false;
    }

    private static PlaceActionOutcome Handled(IReadOnlyList<PlaceSuggestion>? suggestions = null, string? message = null, ListingFormErrors? errors = null) =>
        new(true, suggestions ?? [], message, errors);
}
