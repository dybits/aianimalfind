using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The register and login input rules of US-1 and US-2, checked in Web before anything is sent to Auth. They mirror Auth's
/// validators (Auth stays the authority): the first failing rule per field wins, and the messages are Web's own (<see cref="UiText"/>).
/// A plain class on purpose: Blazor forms have no FluentValidation bridge (plan deviation P2). Field names are
/// <see cref="AuthFailure.EmailField"/> and <see cref="AuthFailure.PasswordField"/>.
/// </summary>
internal static class CredentialsValidator
{
    internal const int EmailMaxLength = 254;
    internal const int PasswordMinLength = 10;
    internal const int PasswordMaxLength = 128;

    /// <summary>Checks the registration form. The result is empty when the input is acceptable.</summary>
    public static IReadOnlyDictionary<string, string> ValidateRegistration(string? email, string? password)
    {
        var errors = new Dictionary<string, string>();

        var normalizedEmail = NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(email))
        {
            errors[AuthFailure.EmailField] = UiText.EmailRequired;
        }
        else if (normalizedEmail.Length > EmailMaxLength)
        {
            errors[AuthFailure.EmailField] = UiText.EmailTooLong;
        }
        else if (!IsValidAddress(normalizedEmail))
        {
            errors[AuthFailure.EmailField] = UiText.EmailInvalid;
        }

        var passwordError = PasswordError(password, email);
        if (passwordError is not null)
        {
            errors[AuthFailure.PasswordField] = passwordError;
        }

        return errors;
    }

    /// <summary>
    /// Checks the sign-in form: both fields are required, the email is at most 254 and the password at most 128 characters.
    /// Nothing here depends on whether an account exists.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ValidateLogin(string? email, string? password)
    {
        var errors = new Dictionary<string, string>();

        if (string.IsNullOrWhiteSpace(email))
        {
            errors[AuthFailure.EmailField] = UiText.EmailRequired;
        }
        else if (email.Trim().Length > EmailMaxLength)
        {
            errors[AuthFailure.EmailField] = UiText.EmailTooLong;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            errors[AuthFailure.PasswordField] = UiText.PasswordRequired;
        }
        else if (password.Length > PasswordMaxLength)
        {
            errors[AuthFailure.PasswordField] = UiText.PasswordTooLong;
        }

        return errors;
    }

    private static string? PasswordError(string? password, string? email)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return UiText.PasswordRequired;
        }

        if (password.Length < PasswordMinLength)
        {
            return UiText.PasswordTooShort;
        }

        if (password.Length > PasswordMaxLength)
        {
            return UiText.PasswordTooLong;
        }

        // Before the letter and digit rules: an email used as the password is reported as exactly that (US-1 outline row 8).
        if (!string.IsNullOrWhiteSpace(email) && string.Equals(NormalizeEmail(password), NormalizeEmail(email), StringComparison.Ordinal))
        {
            return UiText.PasswordSameAsEmail;
        }

        if (!password.Any(char.IsLetter))
        {
            return UiText.PasswordNeedsLetter;
        }

        if (!password.Any(character => character is >= '0' and <= '9'))
        {
            return UiText.PasswordNeedsDigit;
        }

        return null;
    }

    /// <summary>Trimmed, Unicode NFKC normalised and lower case: what "the same address" means to Auth.</summary>
    private static string NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        var trimmed = email.Trim();
        string composed;
        try
        {
            composed = trimmed.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            // Invalid UTF-16 (a lone surrogate): keep the text; the address check rejects it.
            composed = trimmed;
        }

        return composed.ToLowerInvariant().Trim();
    }

    /// <summary>
    /// A single address without a display name: exactly one <c>@</c>, a local part, a dotted domain that is not an IP literal,
    /// and no invisible, control or bidirectional characters. Same rule as Auth's registration validator.
    /// </summary>
    private static bool IsValidAddress(string address)
    {
        var at = address.IndexOf('@', StringComparison.Ordinal);
        if (at < 1 || at != address.LastIndexOf('@') || at == address.Length - 1)
        {
            return false;
        }

        var domain = address[(at + 1)..];
        if (!domain.Contains('.', StringComparison.Ordinal) || domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (ContainsInvisibleOrControlCharacters(address)
            || domain.StartsWith('[') || domain.EndsWith(']')
            || IPAddress.TryParse(domain, out _))
        {
            return false;
        }

        return MailAddress.TryCreate(address, out var parsed) && string.Equals(parsed.Address, address, StringComparison.Ordinal);
    }

    private static bool ContainsInvisibleOrControlCharacters(string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(index), out var rune, out var consumed) != OperationStatus.Done
                || rune == Rune.ReplacementChar)
            {
                return true;
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.Surrogate
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.SpaceSeparator)
            {
                return true;
            }

            index += consumed;
        }

        return false;
    }
}
