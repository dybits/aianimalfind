using System.Collections.Frozen;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.Main;

/// <summary>How a page that only reads reacts to a failed Main call.</summary>
public enum MainReadOutcome
{
    /// <summary>The listing does not exist for this viewer (404): the not-found page.</summary>
    NotFound,

    /// <summary>A closed listing opened by someone else (410): "This listing is no longer active".</summary>
    Gone,

    /// <summary>Too many requests (429).</summary>
    Throttled,

    /// <summary>No usable answer or an outage (timeout, 5xx, 503): "temporarily unavailable".</summary>
    Unavailable,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>
/// Turns a refusal of Main into Web's own words (ADR-0014, design section 3.3). Pure: it sees only the status, the stable code and the
/// field codes, never a body text, so none of Main's text can reach a page. An unknown code on a known field gets the generic field
/// text; an unknown field gets the generic summary.
/// </summary>
internal static partial class MainProblemMapper
{
    private static readonly FrozenDictionary<string, string> _codeTexts = new Dictionary<string, string>
    {
        ["type.required"] = UiText.TypeRequired,
        ["type.invalid"] = UiText.TypeRequired,
        ["species.required"] = UiText.SpeciesRequired,
        ["species.invalid"] = UiText.SpeciesRequired,
        ["occurredOn.required"] = UiText.DateRequired,
        ["occurredOn.invalid"] = UiText.DateInvalid,
        ["occurredOn.in-future"] = UiText.DateInFuture,
        ["occurredOn.too-old"] = UiText.DateTooOld,
        ["areaText.length"] = UiText.AreaInvalid,
        ["latitude.required"] = UiText.LatitudeInvalid,
        ["latitude.invalid"] = UiText.LatitudeInvalid,
        ["latitude.out-of-range"] = UiText.LatitudeInvalid,
        ["latitude.precision"] = UiText.LatitudeInvalid,
        ["longitude.required"] = UiText.LongitudeInvalid,
        ["longitude.invalid"] = UiText.LongitudeInvalid,
        ["longitude.out-of-range"] = UiText.LongitudeInvalid,
        ["longitude.precision"] = UiText.LongitudeInvalid,
        ["radiusMetres.required"] = UiText.RadiusInvalid,
        ["radiusMetres.invalid"] = UiText.RadiusInvalid,
        ["radius.out-of-range"] = UiText.RadiusInvalid,
        ["areaText.unsafe-characters"] = UiText.AreaUnsafe,
        ["description.unsafe-characters"] = UiText.DescriptionUnsafe,
        ["breed.unsafe-characters"] = UiText.BreedUnsafe,
        ["colour.unsafe-characters"] = UiText.ColourUnsafe,
        ["phone.unsafe-characters"] = UiText.PhoneUnsafe,
        ["description.too-long"] = UiText.DescriptionTooLong,
        ["breed.too-long"] = UiText.BreedTooLong,
        ["colour.too-long"] = UiText.ColourTooLong,
        ["chipNumber.invalid"] = UiText.ChipInvalid,
        ["size.invalid"] = UiText.SizeInvalid,
        ["collar.invalid"] = UiText.CollarInvalid,
        ["sightingOnly.not-found"] = UiText.SightingOnlyInvalid,
        ["sightingOnly.invalid"] = UiText.SightingOnlyInvalid,
        ["whereNow.required"] = UiText.WhereNowRequired,
        ["whereNow.invalid"] = UiText.WhereNowRequired,
        ["whereNow.not-allowed"] = UiText.WhereNowNotAllowed,
        ["whereNowName.required"] = UiText.WhereNowNameRequired,
        ["whereNowName.length"] = UiText.WhereNowNameLength,
        ["whereNowName.unsafe-characters"] = UiText.WhereNowNameUnsafe,
        ["photos.found-needs-one"] = UiText.PhotoNeededForFound,
        ["photos.too-many"] = UiText.PhotosTooMany,
        ["photo.too-large"] = UiText.PhotoTooLarge,
        ["photo.unsupported-type"] = UiText.PhotoUnsupportedType,
        ["photo.invalid-image"] = UiText.PhotoInvalid,
        ["phone.invalid"] = UiText.PhoneInvalid,
        ["showEmail.no-email"] = UiText.FieldInvalid,
        ["showEmail.invalid"] = UiText.FieldInvalid,
        ["showPhone.invalid"] = UiText.FieldInvalid,
        ["version.required"] = UiText.ChangedElsewhere,
        ["version.invalid"] = UiText.ChangedElsewhere,
        ["removePhotoIds.invalid"] = UiText.FieldInvalid,
    }.ToFrozenDictionary();

    private static readonly FrozenSet<string> _formFields = new[]
    {
        "type", "species", "occurredOn", "areaText", "latitude", "longitude", "radiusMetres", "description", "breed", "colour", "size",
        "chipNumber", "collar", "sightingOnly", "whereNow", "whereNowName", "photos", "phone", "showEmail", "showPhone", "version", "removePhotoIds",
    }.ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^photos\[(?<index>\d{1,2})\]$")]
    private static partial Regex PhotoField();

    /// <summary>Maps a refused or failed create call.</summary>
    /// <param name="failure">The failure (not a session end and not a 403: those are handled by the navigation first).</param>
    /// <param name="photoCount">How many photos the request carried (a refusal of a request with photos asks to choose them again).</param>
    public static ListingFormErrors MapCreate(MainFailure failure, int photoCount) => Map(failure, photoCount, edit: false);

    /// <summary>Maps a refused or failed edit call: the same codes, with the texts of the edit page (closed listing, changed elsewhere).</summary>
    /// <param name="failure">The failure (not a session end and not a 403: those are handled by the navigation first).</param>
    /// <param name="photoCount">How many new photos the request carried.</param>
    public static ListingFormErrors MapEdit(MainFailure failure, int photoCount) => Map(failure, photoCount, edit: true);

    private static ListingFormErrors Map(MainFailure failure, int photoCount, bool edit)
    {
        ArgumentNullException.ThrowIfNull(failure);

        var reselect = photoCount > 0;
        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return ListingFormErrors.OfSummary(edit ? UiText.ManageUnavailable : UiText.PublishingUnavailable, reselect);
        }

        return failure.StatusCode switch
        {
            400 => MapBadRequest(failure.FieldErrors, photoCount, reselect, edit),
            409 => ListingFormErrors.OfSummary(failure.Code switch
            {
                "active-listing-limit" => UiText.ActiveListingLimit,
                "try-again" => UiText.TryAgainInAMoment,
                "listing-not-editable" => UiText.ListingClosedNoEdit,
                "listing-modified" => UiText.ChangedElsewhere,
                _ => UiText.ReloadAndTryAgain,
            }, reselect),
            413 => ListingFormErrors.OfSummary(UiText.UploadTooLarge, reselect),
            429 when failure.Code == "daily-listing-limit" => ListingFormErrors.OfSummary(UiText.DailyListingLimit, reselect, failure.RetryAfter),
            429 => ListingFormErrors.OfSummary(failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait, reselect, failure.RetryAfter),
            503 => ListingFormErrors.OfSummary(edit ? UiText.ManageUnavailable : UiText.PublishingUnavailable, reselect),
            _ => ListingFormErrors.OfSummary(UiText.ReloadAndTryAgain, reselect),
        };
    }

    /// <summary>
    /// Maps a refused close, reopen or delete to one sentence of Web's own (the page shows it above the form). A 404 and a 401/403 are
    /// handled by the page and the navigation before this is asked.
    /// </summary>
    public static string MapManage(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return UiText.ManageUnavailable;
        }

        return failure.StatusCode switch
        {
            400 => failure.FieldErrors.ContainsKey("reason") ? UiText.CloseReasonRequired : UiText.BadRequest,
            409 => failure.Code switch
            {
                "listing-not-active" => UiText.OnlyActiveCanBeClosed,
                "listing-not-closed" => UiText.OnlyClosedCanBeReopened,
                "active-listing-limit" => UiText.ActiveListingLimit,
                "try-again" => UiText.TryAgainInAMoment,
                "listing-modified" => UiText.ChangedElsewhere,
                _ => UiText.ReloadAndTryAgain,
            },
            429 => failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait,
            503 => UiText.ManageUnavailable,
            _ => UiText.ReloadAndTryAgain,
        };
    }

    /// <summary>
    /// Maps a refused report to one sentence of Web's own (the page shows it above the form). A 404, a 401 and a 403 are handled by the
    /// page and the navigation before this is asked.
    /// </summary>
    public static string MapReport(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return UiText.ManageUnavailable;
        }

        return failure.StatusCode switch
        {
            400 when failure.FieldErrors.ContainsKey("comment") => UiText.ReportCommentTooLong,
            400 when failure.FieldErrors.ContainsKey("reason") => UiText.ReportReasonRequired,
            400 => UiText.BadRequest,
            403 when failure.Code == "own-listing" => UiText.ReportOwnListing,
            409 when failure.Code == "already-reported" => UiText.AlreadyReported,
            429 when failure.Code == "report-limit" => UiText.ReportLimit,
            429 => failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait,
            503 => UiText.ManageUnavailable,
            _ => UiText.ReloadAndTryAgain,
        };
    }

    /// <summary>
    /// Maps a refused moderator action (or a failed moderation read) to one sentence of Web's own. When Auth could not confirm the role
    /// (503 <c>role-check-unavailable</c>) or Main is not reachable the answer is the story's "Moderation is temporarily unavailable.
    /// Try again later." A 401 and a 403 are handled by the navigation before this is asked.
    /// </summary>
    public static string MapModeration(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage || failure.IsRoleCheckOutage)
        {
            return UiText.ModerationUnavailable;
        }

        return failure.StatusCode switch
        {
            400 => failure.FieldErrors.ContainsKey("reason") ? UiText.ModerationReasonRequired : UiText.BadRequest,
            409 => failure.Code switch
            {
                "listing-not-removable" => UiText.ModerationAlreadyRemoved,
                "listing-not-removed" => UiText.ModerationNotRemoved,
                "no-open-reports" => UiText.ModerationNoOpenReports,
                "listing-modified" => UiText.ChangedElsewhere,
                "try-again" => UiText.TryAgainInAMoment,
                _ => UiText.ReloadAndTryAgain,
            },
            429 => failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait,
            503 => UiText.ModerationUnavailable,
            _ => UiText.ReloadAndTryAgain,
        };
    }

    /// <summary>The text of a contact block that could not show the values; <see langword="null"/> when the listing is not available at all (404).</summary>
    public static string? MapContact(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return UiText.ContactUnavailable;
        }

        return failure.StatusCode switch
        {
            429 => UiText.ContactThrottled,
            404 => null,
            _ => UiText.ContactUnavailable,
        };
    }

    private static readonly FrozenDictionary<string, string> _searchTexts = new Dictionary<string, string>
    {
        ["type.invalid"] = UiText.SearchTypeInvalid,
        ["species.invalid"] = UiText.SearchSpeciesInvalid,
        ["sort.invalid"] = UiText.SearchSortInvalid,
        ["sort.needs-origin"] = UiText.SearchSortNeedsOrigin,
        ["from.invalid"] = UiText.SearchDateInvalid,
        ["to.invalid"] = UiText.SearchDateInvalid,
        ["to.before-from"] = UiText.SearchDateOrder,
        ["q.too-long"] = UiText.SearchTextTooLong,
        ["q.too-many-words"] = UiText.SearchTextTooManyWords,
        ["origin.incomplete"] = UiText.SearchOriginIncomplete,
        ["lat.invalid"] = UiText.SearchLatitudeInvalid,
        ["lat.out-of-range"] = UiText.SearchLatitudeInvalid,
        ["lon.invalid"] = UiText.SearchLongitudeInvalid,
        ["lon.out-of-range"] = UiText.SearchLongitudeInvalid,
        ["radiusKm.invalid"] = UiText.SearchRadiusInvalid,
        ["radiusKm.out-of-range"] = UiText.SearchRadiusInvalid,
        ["page.out-of-range"] = UiText.SearchPageInvalid,
        ["pageSize.out-of-range"] = UiText.SearchPageInvalid,
    }.ToFrozenDictionary();

    private static readonly FrozenSet<string> _searchFields = new[]
    {
        "type", "species", "from", "to", "q", "lat", "lon", "radiusKm", "sort", "page", "pageSize",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The Web text of one code of the search endpoint (also used for the values the page cannot read itself), or <see langword="null"/> for an unknown code.</summary>
    public static string? SearchTextOf(string code) => _searchTexts.GetValueOrDefault(code);

    /// <summary>
    /// Maps a failed search to Web's own words: the field messages of a 400 (by field, from the stable codes only; an unknown code or
    /// field gets the generic summary), the wait of a 429, the outage text of everything else. No text of Main is ever shown.
    /// </summary>
    public static ListingFormErrors MapSearch(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return ListingFormErrors.OfSummary(UiText.ListingsUnavailable);
        }

        switch (failure.StatusCode)
        {
            case 400:
                var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
                var unknown = false;
                foreach (var (field, codes) in failure.FieldErrors)
                {
                    var text = _searchFields.Contains(field) ? codes.Select(SearchTextOf).FirstOrDefault(t => t is not null) : null;
                    if (text is null)
                    {
                        unknown = true;
                        continue;
                    }

                    fields[field] = [text];
                }

                return new ListingFormErrors(fields, fields.Count == 0 || unknown ? [UiText.BadRequest] : [], false, null);
            case 429:
                return ListingFormErrors.OfSummary(
                    failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait,
                    false,
                    failure.RetryAfter);
            default:
                return ListingFormErrors.OfSummary(UiText.ListingsUnavailable);
        }
    }

    /// <summary>The Web text of one Main code, or <see langword="null"/> for a code Web does not know.</summary>
    public static string? TextOf(string code) => _codeTexts.GetValueOrDefault(code);

    /// <summary>Classifies a failed read for the pages that show a listing or a list.</summary>
    public static MainReadOutcome ClassifyRead(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return MainReadOutcome.Unavailable;
        }

        return failure.StatusCode switch
        {
            404 => MainReadOutcome.NotFound,
            410 => MainReadOutcome.Gone,
            429 => MainReadOutcome.Throttled,
            503 => MainReadOutcome.Unavailable,
            _ => MainReadOutcome.Other,
        };
    }

    private static ListingFormErrors MapBadRequest(IReadOnlyDictionary<string, string[]> fieldErrors, int photoCount, bool reselect, bool edit)
    {
        var fields = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var unknownField = false;

        foreach (var (field, codes) in fieldErrors)
        {
            var target = field;
            int? photoIndex = null;
            var photoMatch = PhotoField().Match(field);
            if (photoMatch.Success)
            {
                target = "photos";
                photoIndex = int.Parse(photoMatch.Groups["index"].Value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (!_formFields.Contains(target))
            {
                unknownField = true;
                continue;
            }

            foreach (var code in codes)
            {
                var text = edit && code == "photos.found-needs-one" ? UiText.FoundNeedsOnePhoto : TextOf(code) ?? UiText.FieldInvalid;
                if (photoIndex is { } index && photoCount > 1)
                {
                    text = UiText.PhotoNumber(index + 1, text);
                }

                if (!fields.TryGetValue(target, out var messages))
                {
                    fields[target] = messages = [];
                }

                if (!messages.Contains(text, StringComparer.Ordinal))
                {
                    messages.Add(text);
                }
            }
        }

        if (fields.Count == 0)
        {
            return ListingFormErrors.OfSummary(UiText.BadRequest, reselect);
        }

        return new ListingFormErrors(
            fields.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal),
            unknownField ? [UiText.BadRequest] : [],
            reselect);
    }
}
