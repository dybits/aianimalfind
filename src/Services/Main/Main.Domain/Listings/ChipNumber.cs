namespace Main.Domain.Listings;

/// <summary>The outcome of <see cref="ChipNumber.TryNormalize"/>.</summary>
public enum ChipCheck
{
    /// <summary>The input is empty (no chip) or a valid chip.</summary>
    Ok,

    /// <summary>A character other than a letter, digit, space or dash.</summary>
    Characters,

    /// <summary>Too long (raw input over 64 characters, or the normalised value over 23).</summary>
    TooLong,
}

/// <summary>
/// A microchip number. Spaces, dashes and invisible format characters (Unicode category Cf) are removed, ASCII letters are upper-cased, what remains is 1 to 23 ASCII
/// letters or digits (ISO 11784 numbers have 15). The normalised value is what is stored and what matching compares (FEAT-017, ADR-0027).
/// </summary>
public readonly record struct ChipNumber
{
    public const int MaxLength = 23;

    /// <summary>The raw input is capped before normalising, so the normaliser cannot be fed an unbounded string (decision D4).</summary>
    public const int MaxRawLength = 64;

    /// <summary>A chip with fewer characters is stored but never takes part in matching (BR-1).</summary>
    public const int MinMatchKeyLength = 9;

    private ChipNumber(string value) => Value = value;

    public string Value { get; }

    /// <summary>Normalises the input; an empty value (or only separators) means "no chip number" and gives <see langword="null"/>.</summary>
    /// <exception cref="DomainException">The input is not a valid chip number.</exception>
    public static string? Normalize(string? input)
    {
        var check = TryNormalize(input, out var normalized);
        return check switch
        {
            ChipCheck.Ok => normalized is null ? null : new ChipNumber(normalized).Value,
            ChipCheck.Characters => throw new DomainException("chipNumber", DomainErrorCodes.ChipNumberCharacters),
            _ => throw new DomainException("chipNumber", DomainErrorCodes.ChipNumberInvalid),
        };
    }

    /// <summary>The non-throwing form used by the validators.</summary>
    public static ChipCheck TryNormalize(string? input, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrEmpty(input))
        {
            return ChipCheck.Ok;
        }

        if (input.Length > MaxRawLength)
        {
            return ChipCheck.TooLong;
        }

        Span<char> buffer = stackalloc char[MaxRawLength];
        var length = 0;
        foreach (var c in input)
        {
            // Invisible format characters (zero-width space, joiners, word joiner, BOM, soft hyphen) carry no meaning: dropped, as a pasted chip often has them.
            if (char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format || IsSeparator(c))
            {
                continue;
            }

            if (!char.IsAsciiLetterOrDigit(c))
            {
                return ChipCheck.Characters;
            }

            buffer[length++] = char.ToUpperInvariant(c);
        }

        if (length == 0)
        {
            return ChipCheck.Ok;
        }

        if (length > MaxLength)
        {
            return ChipCheck.TooLong;
        }

        normalized = new string(buffer[..length]);
        return ChipCheck.Ok;
    }

    /// <summary>The matching key: the normalised chip itself when it has at least <paramref name="minLength"/> characters, otherwise <see langword="null"/> (BR-1).</summary>
    public static string? MatchKeyOf(string? normalizedChip, int minLength = MinMatchKeyLength) =>
        normalizedChip is not null && normalizedChip.Length >= minLength ? normalizedChip : null;

    private static bool IsSeparator(char c) =>
        c is ' ' or '\t' or ' ' or '-' or '−' || c is >= '‐' and <= '―';
}
