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
    private static readonly string[] _whereNowKinds = [ListingFormInput.WhereNowWithFinder, ListingFormInput.WhereNowShelter, ListingFormInput.WhereNowVetClinic];

    /// <param name="input">The form as submitted.</param>
    /// <param name="photoLengths">The sizes of the chosen files, in order.</param>
    public ListingFormErrors Validate(ListingFormInput input, IReadOnlyList<long> photoLengths)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(photoLengths);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        Require(errors, "type", _types.Contains(input.Type?.Trim(), StringComparer.Ordinal), UiText.TypeRequired);
        Require(errors, "species", _species.Contains(input.Species?.Trim(), StringComparer.Ordinal), UiText.SpeciesRequired);
        ValidateCommon(errors, input);
        ValidateWhereNow(errors, input, input.IsFound);
        ValidatePhotos(errors, input.IsFound, photoLengths);

        return errors.Count == 0 ? ListingFormErrors.None : new ListingFormErrors(errors, []);
    }

    /// <summary>
    /// Checks an edit form: the same fields except type and species (they cannot change), and the photo arithmetic of the stored listing
    /// (the kept photos plus the new files).
    /// </summary>
    /// <param name="input">The form as submitted.</param>
    /// <param name="isFound">Whether the stored listing is a Found one (it then keeps at least one photo).</param>
    /// <param name="existingPhotos">How many photos the listing has now.</param>
    /// <param name="removedPhotos">How many of them are marked for removal.</param>
    /// <param name="newPhotoLengths">The sizes of the new files, in order.</param>
    public ListingFormErrors ValidateEdit(ListingFormInput input, bool isFound, int existingPhotos, int removedPhotos, IReadOnlyList<long> newPhotoLengths)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(newPhotoLengths);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        ValidateCommon(errors, input);
        ValidateWhereNow(errors, input, isFound);
        Require(errors, "version", !string.IsNullOrWhiteSpace(input.Version), UiText.ChangedElsewhere);

        var remaining = existingPhotos - removedPhotos + newPhotoLengths.Count;
        var messages = new List<string>();
        if (remaining > MaxPhotos)
        {
            messages.Add(UiText.PhotosTooMany);
        }
        else if (isFound && remaining < 1)
        {
            messages.Add(UiText.FoundNeedsOnePhoto);
        }

        AddFileMessages(messages, newPhotoLengths);
        if (messages.Count > 0)
        {
            errors["photos"] = [.. messages];
        }

        return errors.Count == 0 ? ListingFormErrors.None : new ListingFormErrors(errors, []);
    }

    private void ValidateCommon(Dictionary<string, string[]> errors, ListingFormInput input)
    {
        ValidateDate(errors, input.OccurredOn);

        var area = input.AreaText?.Trim() ?? string.Empty;
        if (UnsafeText.HasUnsafeCharacters(input.AreaText, allowLineBreaks: false))
        {
            errors["areaText"] = [UiText.AreaUnsafe];
        }
        else
        {
            Require(errors, "areaText", area.Length is >= 3 and <= 100 && area.Any(char.IsLetterOrDigit), UiText.AreaInvalid);
        }

        Require(errors, "latitude", IsCoordinate(input.Latitude, 90), UiText.LatitudeInvalid);
        Require(errors, "longitude", IsCoordinate(input.Longitude, 180), UiText.LongitudeInvalid);
        Require(
            errors,
            "radiusMetres",
            int.TryParse(input.RadiusMetres?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var radius) && radius is >= 50 and <= 10_000,
            UiText.RadiusInvalid);

        RequireText(errors, "description", input.Description, allowLineBreaks: true, 2000, UiText.DescriptionTooLong, UiText.DescriptionUnsafe);
        RequireText(errors, "breed", input.Breed, allowLineBreaks: false, 60, UiText.BreedTooLong, UiText.BreedUnsafe);
        RequireText(errors, "colour", input.Colour, allowLineBreaks: false, 100, UiText.ColourTooLong, UiText.ColourUnsafe);
        Require(errors, "chipNumber", IsChipNumber(input.ChipNumber), UiText.ChipInvalid);
        Require(errors, "size", string.IsNullOrWhiteSpace(input.Size) || _sizes.Contains(input.Size.Trim(), StringComparer.Ordinal), UiText.SizeInvalid);
        Require(errors, "collar", string.IsNullOrWhiteSpace(input.Collar) || _collars.Contains(input.Collar.Trim(), StringComparer.Ordinal), UiText.CollarInvalid);
        if (input.ShowPhone && UnsafeText.HasUnsafeCharacters(input.Phone, allowLineBreaks: false))
        {
            errors["phone"] = [UiText.PhoneUnsafe];
        }
        else
        {
            Require(errors, "phone", !input.ShowPhone || IsPhone(input.Phone), UiText.PhoneInvalid);
        }
    }

    /// <summary>
    /// Where the found animal is now (US-4): asked only for a Found listing that is not a sighting. A shelter or a clinic needs a public
    /// name of 2 to 100 characters without control or format characters; "with me" needs no name (one typed is not sent).
    /// </summary>
    private static void ValidateWhereNow(Dictionary<string, string[]> errors, ListingFormInput input, bool isFound)
    {
        if (!isFound || input.SightingOnly)
        {
            return;
        }

        var kind = input.WhereNow?.Trim();
        if (!_whereNowKinds.Contains(kind, StringComparer.Ordinal))
        {
            errors["whereNow"] = [UiText.WhereNowRequired];
            return;
        }

        if (kind == ListingFormInput.WhereNowWithFinder)
        {
            return;
        }

        if (UnsafeText.HasUnsafeCharacters(input.WhereNowName, allowLineBreaks: false))
        {
            errors["whereNowName"] = [UiText.WhereNowNameUnsafe];
            return;
        }

        var name = input.WhereNowName?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors["whereNowName"] = [kind == ListingFormInput.WhereNowShelter ? UiText.ShelterNameRequired : UiText.ClinicNameRequired];
        }
        else if (name.Length is < 2 or > 100)
        {
            errors["whereNowName"] = [UiText.WhereNowNameLength];
        }
    }

    /// <summary>7 to 15 digits with an optional leading + (the same rule as Main).</summary>
    internal static bool IsPhone(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 16)
        {
            return false;
        }

        var digits = text[0] == '+' ? text[1..] : text;
        return digits.Length is >= 7 and <= 15 && digits.All(char.IsAsciiDigit);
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

        AddFileMessages(messages, lengths);

        if (messages.Count > 0)
        {
            errors["photos"] = [.. messages];
        }
    }

    private static void AddFileMessages(List<string> messages, IReadOnlyList<long> lengths)
    {
        for (var index = 0; index < lengths.Count && index < MaxPhotos; index++)
        {
            var text = lengths[index] > MaxPhotoBytes ? UiText.PhotoTooLarge : lengths[index] <= 0 ? UiText.PhotoInvalid : null;
            if (text is not null)
            {
                messages.Add(lengths.Count > 1 ? UiText.PhotoNumber(index + 1, text) : text);
            }
        }
    }

    /// <summary>The raw value is checked for unsafe characters first (before trimming), then the length of the trimmed value.</summary>
    private static void RequireText(Dictionary<string, string[]> errors, string field, string? value, bool allowLineBreaks, int maxLength, string tooLong, string unsafeMessage)
    {
        if (UnsafeText.HasUnsafeCharacters(value, allowLineBreaks))
        {
            errors[field] = [unsafeMessage];
            return;
        }

        Require(errors, field, (value?.Trim().Length ?? 0) <= maxLength, tooLong);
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
