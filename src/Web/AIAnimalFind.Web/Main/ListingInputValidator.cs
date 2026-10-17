using System.Globalization;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// Web's own check of the new-listing form, for fast feedback before anything is sent: the same rules as Main's validator (Main stays
/// the authority and checks again), with Web's own texts. A plain class: it needs no framework (FEAT-004 precedent). Pure except for
/// the clock it is given.
/// </summary>
internal sealed class ListingInputValidator(TimeProvider time)
{
    /// <summary>The most photos a listing may have.</summary>
    public const int MaxPhotos = 5;

    /// <summary>The largest photo in bytes.</summary>
    public const long MaxPhotoBytes = 5L * 1024 * 1024;

    /// <summary>The whole upload in bytes (the same figure as the body-size gate).</summary>
    public const long MaxRequestBytes = 30L * 1024 * 1024;

    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>A person at UTC+14 may already be on "tomorrow" in UTC terms (plan decision D4); Main applies the same tolerance.</summary>
    private static readonly TimeSpan _futureTolerance = TimeSpan.FromHours(14);

    private static readonly string[] _types = [ListingFormInput.TypeLost, ListingFormInput.TypeFound];
    private static readonly string[] _species = ["Dog", "Cat", "Bird", "Other"];
    private static readonly string[] _sizes = ["Small", "Medium", "Large"];
    private static readonly string[] _collars = ["Yes", "No", "Unknown"];

    /// <param name="input">The form as submitted.</param>
    /// <param name="photoLengths">The sizes of the chosen files, in order.</param>
    public ListingFormErrors Validate(ListingFormInput input, IReadOnlyList<long> photoLengths)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(photoLengths);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        Require(errors, "type", _types.Contains(input.Type?.Trim(), StringComparer.Ordinal), UiText.TypeRequired);
        Require(errors, "species", _species.Contains(input.Species?.Trim(), StringComparer.Ordinal), UiText.SpeciesRequired);
        ValidateDate(errors, input.OccurredOn);

        var area = input.AreaText?.Trim() ?? string.Empty;
        Require(errors, "areaText", area.Length is >= 3 and <= 100 && area.Any(char.IsLetterOrDigit), UiText.AreaInvalid);

        Require(errors, "latitude", IsCoordinate(input.Latitude, 90), UiText.LatitudeInvalid);
        Require(errors, "longitude", IsCoordinate(input.Longitude, 180), UiText.LongitudeInvalid);
        Require(
            errors,
            "radiusMetres",
            int.TryParse(input.RadiusMetres?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var radius) && radius is >= 50 and <= 10_000,
            UiText.RadiusInvalid);

        Require(errors, "description", (input.Description?.Trim().Length ?? 0) <= 2000, UiText.DescriptionTooLong);
        Require(errors, "breed", (input.Breed?.Trim().Length ?? 0) <= 60, UiText.BreedTooLong);
        Require(errors, "colour", (input.Colour?.Trim().Length ?? 0) <= 100, UiText.ColourTooLong);
        Require(errors, "chipNumber", IsChipNumber(input.ChipNumber), UiText.ChipInvalid);
        Require(errors, "size", string.IsNullOrWhiteSpace(input.Size) || _sizes.Contains(input.Size.Trim(), StringComparer.Ordinal), UiText.SizeInvalid);
        Require(errors, "collar", string.IsNullOrWhiteSpace(input.Collar) || _collars.Contains(input.Collar.Trim(), StringComparer.Ordinal), UiText.CollarInvalid);

        ValidatePhotos(errors, input.IsFound, photoLengths);

        return errors.Count == 0 ? ListingFormErrors.None : new ListingFormErrors(errors, []);
    }

    private void ValidateDate(Dictionary<string, string[]> errors, string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors["occurredOn"] = [UiText.DateRequired];
            return;
        }

        if (!DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            errors["occurredOn"] = [UiText.DateInvalid];
            return;
        }

        var now = time.GetUtcNow();
        if (date > DateOnly.FromDateTime((now + _futureTolerance).UtcDateTime))
        {
            errors["occurredOn"] = [UiText.DateInFuture];
        }
        else if (date < DateOnly.FromDateTime(now.UtcDateTime).AddYears(-1))
        {
            errors["occurredOn"] = [UiText.DateTooOld];
        }
    }

    private static void ValidatePhotos(Dictionary<string, string[]> errors, bool found, IReadOnlyList<long> lengths)
    {
        var messages = new List<string>();
        if (lengths.Count > MaxPhotos)
        {
            messages.Add(UiText.PhotosTooMany);
        }
        else if (found && lengths.Count == 0)
        {
            messages.Add(UiText.PhotoNeededForFound);
        }

        for (var index = 0; index < lengths.Count && index < MaxPhotos; index++)
        {
            var text = lengths[index] > MaxPhotoBytes ? UiText.PhotoTooLarge : lengths[index] <= 0 ? UiText.PhotoInvalid : null;
            if (text is not null)
            {
                messages.Add(lengths.Count > 1 ? UiText.PhotoNumber(index + 1, text) : text);
            }
        }

        if (messages.Count > 0)
        {
            errors["photos"] = [.. messages];
        }
    }

    private static void Require(Dictionary<string, string[]> errors, string field, bool valid, string message)
    {
        if (!valid)
        {
            errors[field] = [message];
        }
    }

    private static bool IsCoordinate(string? value, double limit)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)
            || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            || !double.IsFinite(number)
            || Math.Abs(number) > limit)
        {
            return false;
        }

        var scaled = number * 1_000_000d;
        return Math.Abs(scaled - Math.Round(scaled)) < 0.001;
    }

    private static bool IsChipNumber(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) || (text.Length <= 23 && text.All(char.IsAsciiLetterOrDigit));
    }
}
