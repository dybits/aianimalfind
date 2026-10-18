using FluentValidation;
using Main.Domain;
using Main.Domain.Moderation;

namespace Main.Application.Listings;

/// <summary>The "no control or format characters" rule of the public text fields, shared by creating and editing a listing (FEAT-006 US-2).</summary>
internal static class TextRules
{
    /// <summary>
    /// Checks the raw values (before trimming, so a leading tab or U+0085 cannot be trimmed away and accepted). Only the description may
    /// hold line breaks. The failure carries the stable code, never the text.
    /// </summary>
    public static void Check<T>(ValidationContext<T> context, string? areaText, string? description, string? breed, string? colour)
    {
        ArgumentNullException.ThrowIfNull(context);

        Fail(context, areaText, false, "areaText", DomainErrorCodes.AreaTextUnsafe);
        Fail(context, description, true, "description", DomainErrorCodes.DescriptionUnsafe);
        Fail(context, breed, false, "breed", DomainErrorCodes.BreedUnsafe);
        Fail(context, colour, false, "colour", DomainErrorCodes.ColourUnsafe);
    }

    private static void Fail<T>(ValidationContext<T> context, string? value, bool allowLineBreaks, string field, string code)
    {
        if (value is not null && FreeText.HasUnsafeCharacters(value, allowLineBreaks))
        {
            context.AddFailure(field, code);
        }
    }
}
