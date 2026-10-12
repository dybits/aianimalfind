namespace AIAnimalFind.Web.Auth;

/// <summary>Masks email addresses for logs: first character of the local part, <c>***</c>, the full domain. Web's own copy (Web references no Auth project).</summary>
internal static class EmailMask
{
    private const string MaskText = "***";

    /// <summary>Returns <c>a***@example.com</c> for <c>anna.k@example.com</c>; anything that is not an address becomes <c>***</c>.</summary>
    public static string Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return MaskText;
        }

        var trimmed = email.Trim();
        var at = trimmed.LastIndexOf('@');
        if (at < 1 || at == trimmed.Length - 1)
        {
            return MaskText;
        }

        // The first character is a whole code point: an astral character must not be cut into a lone surrogate.
        var first = trimmed.EnumerateRunes().First();
        return string.Concat(first.ToString(), MaskText, trimmed.AsSpan(at));
    }
}
