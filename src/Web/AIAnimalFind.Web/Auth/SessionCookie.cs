namespace AIAnimalFind.Web.Auth;

/// <summary>The names of the session cookie, the antiforgery cookie, the ticket claims and tokens (design sections 5.1 and 7.2).</summary>
internal static class SessionCookie
{
    /// <summary>The authentication scheme of the session cookie.</summary>
    public const string Scheme = "AIAnimalFind.Session";

    /// <summary>The session cookie. The <c>__Host-</c> prefix needs Secure, Path=/ and no Domain.</summary>
    public const string CookieName = "__Host-aaf.session";

    /// <summary>The antiforgery cookie.</summary>
    public const string AntiforgeryCookieName = "__Host-aaf.af";

    /// <summary>The header that carries the antiforgery request token of fetch calls (PR B).</summary>
    public const string AntiforgeryHeaderName = "X-CSRF-TOKEN";

    /// <summary>The authorization policy for the Admin area (convenience only, BR-7).</summary>
    public const string AdminPolicy = "Admin";

    public const string AdminRole = "Admin";

    /// <summary>The policy of the moderation pages: the ticket role Moderator or Admin. It only decides what the UI shows (BR-7); Main asks Auth for the current role on every moderation call.</summary>
    public const string ModeratorPolicy = "Moderator";

    public const string ModeratorRole = "Moderator";

    // Claims inside the ticket. Short names on purpose: nothing maps them to the long claim URIs.
    public const string SubjectClaim = "sub";
    public const string EmailClaim = "email";
    public const string RoleClaim = "role";
    public const string SessionIdClaim = "sid";

    /// <summary>"true" when Auth reported the address as verified (FEAT-013); a ticket without the claim counts as not verified.</summary>
    public const string EmailVerifiedClaim = "email_verified";

    /// <summary>
    /// FEAT-040: the moment after which Auth deletes the unverified account, round-trip UTC (<c>O</c>). Written only while the address is not verified and Auth
    /// named a moment; the cookie holds the <b>moment</b>, never the number of days, so a page works the number out at every view. It only changes a text.
    /// </summary>
    public const string RemovalDueClaim = "removal_due";

    /// <summary>
    /// The removal moment of a signed-in person, or <see langword="null"/>: no claim, an empty or unreadable value, or a verified address (a verified person has
    /// none, whatever an old cookie says).
    /// </summary>
    public static DateTimeOffset? RemovalDueOf(System.Security.Claims.ClaimsPrincipal? user)
    {
        if (user is null || string.Equals(user.FindFirst(EmailVerifiedClaim)?.Value, "true", StringComparison.Ordinal))
        {
            return null;
        }

        var text = user.FindFirst(RemovalDueClaim)?.Value;
        return !string.IsNullOrWhiteSpace(text)
            && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var moment)
                ? moment.ToUniversalTime()
                : null;
    }

    // Tokens inside the ticket (AuthenticationProperties.StoreTokens).
    public const string AccessTokenName = "access_token";
    public const string AccessTokenExpiresAtName = "access_token_expires_at";
    public const string RefreshTokenName = "refresh_token";

    /// <summary><c>HttpContext.Items</c> key set when a refresh proved that the session is over; the login redirect then adds the reason.</summary>
    public const string SessionEndedItemKey = "AIAnimalFind.SessionEnded";

    /// <summary>The query value of <c>reason</c> on <c>/login</c> after the session ended.</summary>
    public const string SessionEndedReason = "session-ended";
}
