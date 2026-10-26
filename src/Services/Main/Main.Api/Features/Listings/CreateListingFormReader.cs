using System.Globalization;
using Main.Api.Hosting;
using Main.Application.Listings.Create;
using Main.Domain.Listings;
using Microsoft.Extensions.Primitives;

namespace Main.Api.Features.Listings;

/// <summary>
/// Reads the multipart form of <c>POST /api/listings</c> into a command. The fields are read by their exact camelCase names, unknown
/// fields are ignored, and a value that cannot be parsed becomes a code (<c>occurredOn.invalid</c>, <c>latitude.required</c>) - the
/// value itself is never echoed. The rules about the parsed values (ranges, lengths, photo count) belong to
/// <see cref="CreateListingValidator"/>.
/// </summary>
internal static class CreateListingFormReader
{
    internal const string PhotosField = "photos";
    internal const string DateFormat = "yyyy-MM-dd";

    /// <summary>The outcome of reading the form: a command, or the field errors that stopped it.</summary>
    internal sealed record FormReadResult(CreateListingCommand? Command, IReadOnlyDictionary<string, string[]> Errors);

    public static FormReadResult Read(IFormCollection form, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(user);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var type = RequiredEnum<ListingType>(form, "type", errors);
        var species = RequiredEnum<Species>(form, "species", errors);
        var occurredOn = RequiredDate(form, "occurredOn", errors);
        var latitude = RequiredDouble(form, "latitude", errors);
        var longitude = RequiredDouble(form, "longitude", errors);
        var radius = RequiredInt(form, "radiusMetres", errors);
        var size = OptionalEnum<AnimalSize>(form, "size", errors);
        var collar = OptionalEnum<CollarInfo>(form, "collar", errors) ?? CollarInfo.Unknown;
        var sightingOnly = Flag(form, "sightingOnly", errors);
        var whereNow = OptionalEnum<WhereNowKind>(form, "whereNow", errors);
        var showEmail = Flag(form, "showEmail", errors);
        var showPhone = Flag(form, "showPhone", errors);

        if (errors.Count > 0 || type is null || species is null || occurredOn is null || latitude is null || longitude is null || radius is null)
        {
            return new FormReadResult(null, errors);
        }

        var photos = form.Files
            .Where(file => string.Equals(file.Name, PhotosField, StringComparison.Ordinal))
            .Select(file => new PhotoUpload(file.Length, file.OpenReadStream))
            .ToList();

        var command = new CreateListingCommand(
            user.Id,
            user.Email!,
            type.Value,
            species.Value,
            occurredOn.Value,
            Text(form, "areaText") ?? string.Empty,
            latitude.Value,
            longitude.Value,
            radius.Value,
            Text(form, "description"),
            Text(form, "breed"),
            Text(form, "colour"),
            size,
            Text(form, "chipNumber"),
            collar,
            sightingOnly,
            photos,
            showEmail,
            showPhone,
            Text(form, "phone"),
            whereNow,
            Text(form, "whereNowName"));

        return new FormReadResult(command, errors);
    }

    internal static string? Text(IFormCollection form, string field) =>
        form.TryGetValue(field, out var values) ? First(values) : null;

    internal static string? First(StringValues values) => values.Count == 0 ? null : values[0];

    internal static T? RequiredEnum<T>(IFormCollection form, string field, Dictionary<string, string[]> errors)
        where T : struct, Enum
    {
        var text = Text(form, field)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors[field] = [$"{field}.required"];
            return null;
        }

        if (TryParseEnum<T>(text, out var value))
        {
            return value;
        }

        errors[field] = [$"{field}.invalid"];
        return null;
    }

    internal static T? OptionalEnum<T>(IFormCollection form, string field, Dictionary<string, string[]> errors)
        where T : struct, Enum
    {
        var text = Text(form, field)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (TryParseEnum<T>(text, out var value))
        {
            return value;
        }

        errors[field] = [$"{field}.invalid"];
        return null;
    }

    /// <summary>Accepts the names of the enum (any case), never a number: <c>"7"</c> is not a species.</summary>
    internal static bool TryParseEnum<T>(string text, out T value)
        where T : struct, Enum
    {
        // A comma list is the OR of its names for Enum.TryParse ("Dog,Cat" would become Bird): never a species, size or collar.
        if (text.Contains(','))
        {
            value = default;
            return false;
        }

        return Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value) && !char.IsDigit(text[0]) && text[0] != '-';
    }

    internal static DateOnly? RequiredDate(IFormCollection form, string field, Dictionary<string, string[]> errors)
    {
        var text = Text(form, field)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors[field] = [$"{field}.required"];
            return null;
        }

        if (DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors[field] = [$"{field}.invalid"];
        return null;
    }

    internal static double? RequiredDouble(IFormCollection form, string field, Dictionary<string, string[]> errors)
    {
        var text = Text(form, field)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors[field] = [$"{field}.required"];
            return null;
        }

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
        {
            return number;
        }

        errors[field] = [$"{field}.invalid"];
        return null;
    }

    internal static int? RequiredInt(IFormCollection form, string field, Dictionary<string, string[]> errors)
    {
        var text = Text(form, field)?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors[field] = [$"{field}.required"];
            return null;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        errors[field] = [$"{field}.invalid"];
        return null;
    }

    internal static bool Flag(IFormCollection form, string field, Dictionary<string, string[]> errors)
    {
        var text = Text(form, field)?.Trim();
        switch (text?.ToLowerInvariant())
        {
            case null or "" or "false" or "off" or "0":
                return false;
            case "true" or "on" or "1":
                return true;
            default:
                errors[field] = [$"{field}.invalid"];
                return false;
        }
    }
}
