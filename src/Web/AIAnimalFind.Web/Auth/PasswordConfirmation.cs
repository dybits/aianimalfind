namespace AIAnimalFind.Web.Auth;

/// <summary>What the two password boxes of the registration form say about each other.</summary>
public enum PasswordConfirmation
{
    /// <summary>Both are the same, including both empty: the form goes on as before (the usual checks say what is missing).</summary>
    Same,

    /// <summary>A password was typed and the second box is empty.</summary>
    ConfirmMissing,

    /// <summary>Both were typed and they differ.</summary>
    Different,

    /// <summary>The second box was filled and the first is empty.</summary>
    PasswordMissing,
}

/// <summary>
/// The check of the second password box (slice 9). It is made in Web, before anything is sent to Auth, and the confirmation value is never sent
/// anywhere, never logged and never part of a message. The comparison is ordinal and exact, with no trimming: a password with spaces goes through
/// exactly as it was typed.
/// </summary>
internal static class PasswordConfirmationCheck
{
    public static PasswordConfirmation Check(string? password, string? confirmation)
    {
        var first = password ?? string.Empty;
        var second = confirmation ?? string.Empty;

        if (string.Equals(first, second, StringComparison.Ordinal))
        {
            return PasswordConfirmation.Same;
        }

        if (first.Length == 0)
        {
            return PasswordConfirmation.PasswordMissing;
        }

        return second.Length == 0 ? PasswordConfirmation.ConfirmMissing : PasswordConfirmation.Different;
    }
}
