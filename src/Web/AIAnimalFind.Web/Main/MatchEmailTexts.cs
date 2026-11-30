namespace AIAnimalFind.Web.Main;

/// <summary>The fixed texts of the match e-mail settings and the stop page (FEAT-025). No text of Main is ever shown: a failure maps to one of these.</summary>
internal static class MatchEmailTexts
{
    /// <summary>The section title on the account page.</summary>
    public const string Heading = "Match e-mails";

    public const string AiLabel = "E-mail me about very likely AI matches (up to 3 a day)";

    public const string AiHelp = "A very likely match is a listing our AI thinks looks like yours. The e-mail names only your own listing and the type, species and approximate area of the other one. "
        + "E-mails about a listing with the same microchip number cannot be switched off while your listing is active.";

    public const string Save = "Save";

    public const string Unavailable = "Settings are not available right now.";

    /// <summary>The names of the notices of <c>/account?saved=</c> (a fixed list: a crafted link cannot show anything else).</summary>
    public const string SavedName = "match-emails";

    public const string FailedName = "match-emails-failed";

    public const string SavedNotice = "Your e-mail settings were saved.";

    public const string FailedNotice = "Your settings could not be saved. Try again later.";

    /// <summary>The path of the form post on the account page.</summary>
    public const string SavePath = "/account/match-emails";

    /// <summary>The page that every AI-match e-mail links to (no query, no token).</summary>
    public const string StopPath = "/account/match-emails/stop";

    public const string StopHeading = "Stop AI-match e-mails?";

    public const string StopText = "You will no longer get e-mails about very likely AI matches. E-mails about a listing with the same microchip number stay on while your listing is active.";

    public const string StopButton = "Stop AI-match e-mails";

    public const string StopKeep = "Keep them on";

    public const string StoppedHeading = "AI-match e-mails are off";

    public const string StoppedText = "You will no longer get AI-match e-mails. Turn them back on in your account.";

    public const string AlreadyOffHeading = "AI-match e-mails are already off";

    public const string AlreadyOffText = "You are not getting AI-match e-mails. You can turn them back on in your account.";

    public const string StopFailed = "The setting could not be changed right now. Try again later.";

    public const string AccountLink = "Go to your account";

    /// <summary>The notice for a <c>saved</c> query value, or <see langword="null"/> when it is not one of the two names.</summary>
    public static string? NoticeFor(string? saved) => saved switch
    {
        SavedName => SavedNotice,
        FailedName => FailedNotice,
        _ => null,
    };
}
