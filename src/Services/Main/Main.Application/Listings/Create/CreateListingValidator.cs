using FluentValidation;
using Main.Application.Photos;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Create;

/// <summary>
/// The field rules of <c>POST /api/listings</c> (design section 3.1) and the photo count and size rules, checked from the announced
/// upload sizes before any photo is read. Every message is a stable code (design section 3.3): the Web client maps it to its own text
/// and nothing a user typed is ever echoed. The error keys are the camelCase form fields; a photo error is keyed <c>photos[i]</c>
/// (0-based, in upload order).
/// </summary>
public sealed class CreateListingValidator : AbstractValidator<CreateListingCommand>
{
    /// <summary>An <c>occurredOn</c> may be this far ahead of UTC now: a user at UTC+14 may already be on "tomorrow" (decision D4).</summary>
    internal static readonly TimeSpan FutureTolerance = TimeSpan.FromHours(14);

    public const string TypeInvalid = "type.invalid";
    public const string SpeciesInvalid = "species.invalid";
    public const string SizeInvalid = "size.invalid";
    public const string CollarInvalid = "collar.invalid";
    public const string OccurredOnInFuture = "occurredOn.in-future";
    public const string OccurredOnTooOld = "occurredOn.too-old";

    public CreateListingValidator(TimeProvider time, IOptions<ListingsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(options);

        RuleFor(command => command.Type).IsInEnum().OverridePropertyName("type").WithMessage(TypeInvalid);
        RuleFor(command => command.Species).IsInEnum().OverridePropertyName("species").WithMessage(SpeciesInvalid);
        RuleFor(command => command.Size).Must(size => size is null || Enum.IsDefined(size.Value)).OverridePropertyName("size").WithMessage(SizeInvalid);
        RuleFor(command => command.Collar).IsInEnum().OverridePropertyName("collar").WithMessage(CollarInvalid);

        RuleFor(command => command.OccurredOn).Custom((occurredOn, context) =>
        {
            var now = time.GetUtcNow();
            var latest = DateOnly.FromDateTime((now + FutureTolerance).UtcDateTime);
            var earliest = DateOnly.FromDateTime(now.UtcDateTime).AddYears(-1);

            if (occurredOn > latest)
            {
                context.AddFailure("occurredOn", OccurredOnInFuture);
            }
            else if (occurredOn < earliest)
            {
                context.AddFailure("occurredOn", OccurredOnTooOld);
            }
        });

        RuleFor(command => command.AreaText)
            .Must(text => AreaText.IsValid(text))
            .OverridePropertyName("areaText")
            .WithMessage(DomainErrorCodes.AreaTextLength);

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
            .Must(IsValidChipNumber)
            .OverridePropertyName("chipNumber")
            .WithMessage(DomainErrorCodes.ChipNumberInvalid);

        RuleFor(command => command)
            .Must(command => !command.SightingOnly || command.Type == ListingType.Found)
            .OverridePropertyName("sightingOnly")
            .WithMessage(DomainErrorCodes.SightingOnlyNotFound);

        RuleFor(command => command).Custom((command, context) =>
            WhereNowRules.Check(context, command.Type, command.SightingOnly, command.WhereNow, command.WhereNowName));

        RuleFor(command => command).Custom((command, context) =>
            TextRules.Check(context, command.AreaText, command.Description, command.Breed, command.Colour));

        RuleFor(command => command).Custom((command, context) =>
            ContactRules.Check(context, command.ShowEmail, command.Email, command.ShowPhone, command.Phone));

        RuleFor(command => command.Photos).Custom((photos, context) =>
        {
            var limits = options.Value;
            var command = context.InstanceToValidate;

            if (photos.Count > limits.MaxPhotos)
            {
                context.AddFailure("photos", DomainErrorCodes.PhotosTooMany);
            }
            else if (command.Type == ListingType.Found && photos.Count == 0)
            {
                context.AddFailure("photos", DomainErrorCodes.PhotosFoundNeedsOne);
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

    private static bool IsValidChipNumber(string? chipNumber)
    {
        var trimmed = chipNumber?.Trim();
        return string.IsNullOrEmpty(trimmed) || (trimmed.Length <= ChipNumber.MaxLength && trimmed.All(char.IsAsciiLetterOrDigit));
    }
}
