namespace AIAnimalFind.Web.Auth;

/// <summary>The fixed paths and notice names of e-mail verification (FEAT-013). Nothing here comes from a request: no token, no address.</summary>
internal static class VerificationPaths
{
    /// <summary>The status and resend page of a signed-in person.</summary>
    public const string StatusPath = "/account/email-verification";

    /// <summary>The page the link in the e-mail opens (static; the token is only a query value that is put into a hidden field).</summary>
    public const string VerifyPath = "/verify-email";

    /// <summary>The POST that confirms a link (antiforgery).</summary>
    public const string ConfirmPostPath = "/verify-email/confirm";

    /// <summary>The POST that asks for a new link (antiforgery).</summary>
    public const string ResendPostPath = "/account/email-verification/resend";

    /// <summary>The GET that re-reads the account and renews the session cookie when the address became verified elsewhere.</summary>
    public const string SyncPath = "/account/email-verification/sync";

    /// <summary>The page the sync endpoint returns to: <c>synced=1</c> tells the status page it must not redirect to sync again (SEC-013-02).</summary>
    public const string SyncedStatusPath = StatusPath + "?synced=1";

    /// <summary>The status page after registration: <c>?sent=1</c> when the mail was sent, <c>?sent=0</c> otherwise.</summary>
    public static string StatusPage(bool mailSent) => $"{StatusPath}?sent={(mailSent ? "1" : "0")}";

    // The names of the results the POST endpoints put into the redirect (fixed list; page texts are chosen from them).
    public const string ResultVerified = "verified";
    public const string ResultAlreadyVerified = "already";
    public const string ResultExpired = "expired";
    public const string ResultNoLongerValid = "no-longer-valid";
    public const string ResultInvalid = "invalid";
    public const string ResultSent = "sent";
    public const string ResultCooldown = "cooldown";
    public const string ResultHourlyLimit = "hourly-limit";
    public const string ResultUnavailable = "unavailable";
    public const string ResultThrottled = "throttled";
}
