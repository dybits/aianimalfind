namespace Main.Domain.Listings;

/// <summary>A microchip number: letters and digits only, at most 23 characters (ISO 11784 numbers have 15). Author and staff see it, nobody else.</summary>
public readonly record struct ChipNumber
{
    public const int MaxLength = 23;

    private ChipNumber(string value) => Value = value;

    public string Value { get; }

    /// <summary>Trims the input; an empty value means "no chip number" and returns <see langword="null"/>.</summary>
    public static string? Normalize(string? input)
    {
        var trimmed = input?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > MaxLength || !trimmed.All(char.IsAsciiLetterOrDigit))
        {
            throw new DomainException("chipNumber", DomainErrorCodes.ChipNumberInvalid);
        }

        return new ChipNumber(trimmed).Value;
    }
}
