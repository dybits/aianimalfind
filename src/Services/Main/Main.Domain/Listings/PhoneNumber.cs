using System.Text.RegularExpressions;

namespace Main.Domain.Listings;

/// <summary>
/// A phone number the author chooses to share: 7 to 15 digits with an optional leading <c>+</c> after trimming (spaces inside are not
/// allowed; the client may format it for display). Personal data: stored only while it is shared, shown to signed-in users only, never
/// logged.
/// </summary>
public static partial class PhoneNumber
{
    /// <summary>The longest stored value (a <c>+</c> and 15 digits); the column is <c>varchar(16)</c>.</summary>
    public const int MaxLength = 16;

    [GeneratedRegex(@"^\+?[0-9]{7,15}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Pattern();

    /// <summary>True when the trimmed input is a valid number.</summary>
    public static bool IsValid(string? input) => Normalize(input) is not null;

    /// <summary>The trimmed number, or <see langword="null"/> when the input is empty or not a valid number.</summary>
    public static string? Normalize(string? input)
    {
        var trimmed = input?.Trim();
        return !string.IsNullOrEmpty(trimmed) && trimmed.Length <= MaxLength && Pattern().IsMatch(trimmed) ? trimmed : null;
    }

    /// <summary>The trimmed number of a valid input.</summary>
    /// <exception cref="DomainException">The input is empty or not a valid number.</exception>
    public static string Create(string? input) =>
        Normalize(input) ?? throw new DomainException("phone", DomainErrorCodes.PhoneInvalid);
}
