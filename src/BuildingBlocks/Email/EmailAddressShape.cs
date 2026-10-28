namespace AIAnimalFind.Email;

/// <summary>
/// The shape check of a single plain address (<c>local@domain</c>): enough to refuse header injection (CR, LF), lists, display names
/// and angle brackets. It is not a deliverability check.
/// </summary>
internal static class EmailAddressShape
{
    /// <summary><see langword="true"/> when <paramref name="value"/> is exactly one plain address.</summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != value.LastIndexOf('@') || at == value.Length - 1)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character) || char.IsWhiteSpace(character) || character is ',' or ';' or '<' or '>' or '"' or '(' or ')' or '\\')
            {
                return false;
            }
        }

        var domain = value.AsSpan(at + 1);
        return domain.IndexOf('.') > 0 && domain[^1] != '.' && domain[0] != '.';
    }
}
