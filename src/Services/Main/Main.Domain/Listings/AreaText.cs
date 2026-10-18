using Main.Domain.Moderation;

namespace Main.Domain.Listings;

/// <summary>The free-text area of a listing ("Vilnius, Antakalnis"): 3 to 100 characters after trimming.</summary>
public readonly record struct AreaText
{
    public const int MinLength = 3;
    public const int MaxLength = 100;

    private AreaText(string value) => Value = value;

    public string Value { get; }

    /// <summary>The part after the last comma ("Vilnius, Antakalnis" becomes "Antakalnis"); the whole text when there is no usable segment.</summary>
    public string LastSegment
    {
        get
        {
            var segment = Value[(Value.LastIndexOf(',') + 1)..].Trim();
            return segment.Length == 0 ? Value.TrimEnd(',', ' ') : segment;
        }
    }

    /// <summary>3 to 100 characters after trimming, and at least one letter or digit (an area of only punctuation names nothing).</summary>
    public static bool IsValid(string? input)
    {
        var trimmed = input?.Trim() ?? string.Empty;
        return trimmed.Length is >= MinLength and <= MaxLength && trimmed.Any(char.IsLetterOrDigit);
    }

    public static AreaText Create(string? input)
    {
        if (input is not null && FreeText.HasUnsafeCharacters(input, allowLineBreaks: false))
        {
            throw new DomainException("areaText", DomainErrorCodes.AreaTextUnsafe);
        }

        var trimmed = input?.Trim() ?? string.Empty;
        return !IsValid(trimmed)
            ? throw new DomainException("areaText", DomainErrorCodes.AreaTextLength)
            : new AreaText(trimmed);
    }
}
