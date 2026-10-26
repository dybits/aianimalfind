using FluentValidation;
using Main.Application.Listings.Create;
using Main.Application.Photos;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Edit;

/// <summary>
/// The field rules of <c>PUT /api/listings/{id}</c>: the create rules without type and species, plus the row version and the list of
/// photos to remove. Messages are stable codes; a photo error is keyed <c>photos[i]</c> (the i-th new file). The rules that need the
/// stored listing (the photo count after the change, the Found photo, the status) belong to the aggregate.
/// </summary>
public sealed class EditListingValidator : AbstractValidator<EditListingCommand>
{
    public EditListingValidator(TimeProvider time, IOptions<ListingsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(options);

        RuleFor(command => command.Version)
            .Must(version => version is { Length: > 0 and <= 16 })
            .OverridePropertyName("version")
            .WithMessage(DomainErrorCodes.VersionInvalid);
        RuleFor(command => command.Size).Must(size => size is null || Enum.IsDefined(size.Value)).OverridePropertyName("size").WithMessage(CreateListingValidator.SizeInvalid);
        RuleFor(command => command.Collar).IsInEnum().OverridePropertyName("collar").WithMessage(CreateListingValidator.CollarInvalid);

        RuleFor(command => command.OccurredOn).Custom((occurredOn, context) =>
        {
            var now = time.GetUtcNow();
            var latest = DateOnly.FromDateTime((now + CreateListingValidator.FutureTolerance).UtcDateTime);
            var earliest = DateOnly.FromDateTime(now.UtcDateTime).AddYears(-1);

            if (occurredOn > latest)
            {
                context.AddFailure("occurredOn", CreateListingValidator.OccurredOnInFuture);
            }
            else if (occurredOn < earliest)
            {
                context.AddFailure("occurredOn", CreateListingValidator.OccurredOnTooOld);
            }
        });

        RuleFor(command => command.AreaText).Must(text => AreaText.IsValid(text)).OverridePropertyName("areaText").WithMessage(DomainErrorCodes.AreaTextLength);

        RuleFor(command => command).Custom((command, context) =>
        {
            if (!GeoPoint.TryCreate(command.Latitude, command.Longitude, out _, out var field, out var code))
            {
                context.AddFailure(field!, code!);
            }
        });

        RuleFor(command => command.RadiusMetres)
            .InclusiveBetween(Radius.MinMetres, Radius.MaxMetres)
            .OverridePropertyName("radiusMetres")
            .WithMessage(DomainErrorCodes.RadiusOutOfRange);

        RuleFor(command => command.Description)
            .Must(text => (text?.Trim().Length ?? 0) <= Listing.MaxDescriptionLength)
            .OverridePropertyName("description")
            .WithMessage(DomainErrorCodes.DescriptionTooLong);
        RuleFor(command => command.Breed)
            .Must(text => (text?.Trim().Length ?? 0) <= Listing.MaxBreedLength)
            .OverridePropertyName("breed")
            .WithMessage(DomainErrorCodes.BreedTooLong);
        RuleFor(command => command.Colour)
            .Must(text => (text?.Trim().Length ?? 0) <= Listing.MaxColourLength)
            .OverridePropertyName("colour")
            .WithMessage(DomainErrorCodes.ColourTooLong);

        RuleFor(command => command.ChipNumber)
            .Must(chip =>
            {
                var trimmed = chip?.Trim();
                return string.IsNullOrEmpty(trimmed) || (trimmed.Length <= ChipNumber.MaxLength && trimmed.All(char.IsAsciiLetterOrDigit));
            })
            .OverridePropertyName("chipNumber")
            .WithMessage(DomainErrorCodes.ChipNumberInvalid);

        // The type of the listing is not in the command: only "a sighting carries none" is checked here. Kind and name rules belong to the
        // aggregate, which refuses a Lost listing (whereNow.not-allowed) before it looks at the name.
        RuleFor(command => command).Custom((command, context) =>
        {
            if (command.SightingOnly && (command.WhereNow is not null || !string.IsNullOrWhiteSpace(command.WhereNowName)))
            {
                context.AddFailure("whereNow", DomainErrorCodes.WhereNowNotAllowed);
            }
        });

        RuleFor(command => command).Custom((command, context) =>
            TextRules.Check(context, command.AreaText, command.Description, command.Breed, command.Colour));

        RuleFor(command => command).Custom((command, context) =>
            ContactRules.Check(context, command.ShowEmail, command.Email, command.ShowPhone, command.Phone));

        RuleFor(command => command.RemovePhotoIds)
            .Must(ids => ids.Count <= options.Value.MaxPhotos && ids.All(id => id != Guid.Empty))
            .OverridePropertyName("removePhotoIds")
            .WithMessage(DomainErrorCodes.RemovePhotoIdsInvalid);

        RuleFor(command => command.NewPhotos).Custom((photos, context) =>
        {
            var limits = options.Value;

            if (photos.Count > limits.MaxPhotos)
            {
                context.AddFailure("photos", DomainErrorCodes.PhotosTooMany);
            }

            for (var index = 0; index < photos.Count; index++)
            {
                if (photos[index].Length > limits.MaxPhotoBytes)
                {
                    context.AddFailure($"photos[{index}]", PhotoErrorCodes.TooLarge);
                }
                else if (photos[index].Length <= 0)
                {
                    context.AddFailure($"photos[{index}]", PhotoErrorCodes.InvalidImage);
                }
            }
        });
    }
}
