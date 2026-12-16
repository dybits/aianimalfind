namespace Main.Domain.Listings;

/// <summary>
/// The one line-break rule of a description (FEAT-035, D4): <c>\r\n</c> becomes <c>\n</c>, then a lone <c>\r</c> becomes <c>\n</c>. A browser counts a line break as one character for
/// <c>maxlength</c> but posts it as CRLF, so a text near the limit used to pass the form and be refused here. This is not <c>ReplaceLineEndings</c>, which would also turn U+0085,
/// U+2028 and U+2029 into line breaks and so hide them from the unsafe-character check. Stored texts are not touched; they become LF at the next save.
/// </summary>
public static class LineBreaks
{
    /// <summary>The text with LF line breaks; <see langword="null"/> stays <see langword="null"/>.</summary>
    public static string? ToLf(string? text) =>
        text?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
