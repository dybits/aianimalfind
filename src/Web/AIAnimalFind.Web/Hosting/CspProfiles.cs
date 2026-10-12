namespace AIAnimalFind.Web.Hosting;

/// <summary>The Content-Security-Policy values (design section 7.3). One profile exists so far; the Google profile arrives with Google sign-in.</summary>
internal static class CspProfiles
{
    /// <summary>
    /// Scripts and styles only from this origin, so an inline script or a style attribute is blocked: markup must use files under
    /// <c>wwwroot</c> and <c>data-</c> attributes. No framing, no plug-ins, no base tag, forms only to this origin.
    /// </summary>
    public const string Default =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        "img-src 'self' data:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "frame-src 'none'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";
}
