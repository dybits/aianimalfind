using Main.Api.Hosting;
using Main.Application.Listings.Create;
using Main.Application.Listings.Edit;
using Main.Domain;
using Main.Domain.Listings;
using static Main.Api.Features.Listings.CreateListingFormReader;

namespace Main.Api.Features.Listings;

/// <summary>
/// Reads the multipart form of <c>PUT /api/listings/{id}</c> into a command. The fields are those of the create form without
/// <c>type</c> and <c>species</c> (a listing keeps both), plus <c>version</c> (base64, from the author view), <c>removePhotoIds</c>
/// (repeated, one guid each) and the new files in <c>photos</c>. A value that cannot be parsed becomes a code and is never echoed.
/// </summary>
internal static class EditListingFormReader
{
    /// <summary>The outcome of reading the form: a command, or the field errors that stopped it.</summary>
    internal sealed record FormReadResult(EditListingCommand? Command, IReadOnlyDictionary<string, string[]> Errors);

    public static FormReadResult Read(IFormCollection form, Guid listingId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(user);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var version = Version(form, errors);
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
        var removeIds = RemovePhotoIds(form, errors);

        if (errors.Count > 0 || version is null || occurredOn is null || latitude is null || longitude is null || radius is null)
        {
            return new FormReadResult(null, errors);
        }

        var photos = form.Files
            .Where(file => string.Equals(file.Name, PhotosField, StringComparison.Ordinal))
            .Select(file => new PhotoUpload(file.Length, file.OpenReadStream))
            .ToList();

        var command = new EditListingCommand(
            user.Id,
            user.Email!,
            listingId,
            version,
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
            showEmail,
            showPhone,
            Text(form, "phone"),
            removeIds,
            photos,
            whereNow,
            Text(form, "whereNowName"));

        return new FormReadResult(command, errors);
    }

    /// <summary>The row version round-tripped from the author view: base64, at most 16 bytes.</summary>
    private static byte[]? Version(IFormCollection form, Dictionary<string, string[]> errors)
    {
        var text = Text(form, "version")?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors["version"] = ["version.required"];
            return null;
        }

        var buffer = new byte[16];
        if (text.Length <= 24 && Convert.TryFromBase64String(text, buffer, out var written) && written > 0)
        {
            return buffer[..written];
        }

        errors["version"] = [DomainErrorCodes.VersionInvalid];
        return null;
    }

    /// <summary>Every <c>removePhotoIds</c> value must be a guid; at most 5 distinct ones are meaningful.</summary>
    private static List<Guid> RemovePhotoIds(IFormCollection form, Dictionary<string, string[]> errors)
    {
        var ids = new List<Guid>();
        if (!form.TryGetValue("removePhotoIds", out var values))
        {
            return ids;
        }

        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (!Guid.TryParse(value, out var id) || id == Guid.Empty || ids.Count >= 16)
            {
                errors["removePhotoIds"] = [DomainErrorCodes.RemovePhotoIdsInvalid];
                return ids;
            }

            ids.Add(id);
        }

        return ids;
    }
}
