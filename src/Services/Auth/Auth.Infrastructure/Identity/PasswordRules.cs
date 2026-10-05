namespace Auth.Infrastructure.Identity;

/// <summary>
/// The password policy of US-4, shared by the request validator and the Identity password validator:
/// 10-128 characters, at least one Unicode letter and one digit (0-9), not equal to the email address.
/// </summary>
public static class PasswordRules
{
    /// <summary>Minimum password length.</summary>
    public const int MinLength = 10;

    /// <summary>Maximum password length.</summary>
    public const int MaxLength = 128;

    /// <summary>Message for a password that is too short.</summary>
    public const string TooShortMessage = "Password must be at least 10 characters.";

    /// <summary>Message for a password that is too long.</summary>
    public const string TooLongMessage = "Password must be at most 128 characters.";

    /// <summary>Message for a password without a letter.</summary>
    public const string RequiresLetterMessage = "Password must contain at least one letter.";

    /// <summary>Message for a password without a digit.</summary>
    public const string RequiresDigitMessage = "Password must contain at least one digit.";

    /// <summary>Message for a password that equals the email address.</summary>
    public const string SameAsEmailMessage = "Password must not be the same as the email address.";

    /// <summary>True when the password contains at least one Unicode letter.</summary>
    public static bool HasLetter(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return password.Any(char.IsLetter);
    }

    /// <summary>True when the password contains at least one digit 0-9.</summary>
    public static bool HasDigit(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return password.Any(character => character is >= '0' and <= '9');
    }

    /// <summary>True when the password equals the email address after both are normalised like an email key (trimmed, NFKC, lower case).</summary>
    public static bool IsSameAsEmail(string password, string? email)
    {
        ArgumentNullException.ThrowIfNull(password);
        return !string.IsNullOrWhiteSpace(email)
            && string.Equals(EmailNormalizer.Normalize(password), EmailNormalizer.Normalize(email), StringComparison.Ordinal);
    }
}
