namespace AIAnimalFind.Web.Components.Listings;

/// <summary>
/// The server-side rule of the collapsed description (FEAT-035, D6): a text that would need more than <see cref="MaxLines"/> lines on the desktop note
/// is rendered collapsed (a native <c>details</c> before the paragraph and a CSS clamp). The rule is an estimate of the lines, not a measurement:
/// every LF-separated line takes at least one line, and one line holds about <see cref="CharactersPerLine"/> characters.
/// </summary>
internal static class DescriptionCollapse
{
    /// <summary>The lines above which the text is collapsed.</summary>
    public const int MaxLines = 8;

    /// <summary>The estimated characters of one line of the note.</summary>
    public const int CharactersPerLine = 46;

    /// <summary>True when the text needs more than <see cref="MaxLines"/> estimated lines.</summary>
    public static bool NeedsCollapse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var lines = 0;
        foreach (var line in text.Split('\n'))
        {
            lines += Math.Max(1, (line.Length + CharactersPerLine - 1) / CharactersPerLine);
            if (lines > MaxLines)
            {
                return true;
            }
        }

        return false;
    }
}
