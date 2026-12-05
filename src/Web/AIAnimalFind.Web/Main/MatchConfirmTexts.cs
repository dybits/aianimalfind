using System.Globalization;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// Every user-facing text of the "this is my pet" confirmation on a match card (FEAT-029) in one place, in Web's own words: nothing here comes from Main. The consent text is the
/// catalogue entry "origin 2, version 1" of the architecture (section 3.2); change its meaning and you bump <see cref="ConsentVersion"/> and
/// <c>ContactRequests:MatchConsentVersion</c> together.
/// </summary>
internal static class MatchConfirmTexts
{
    /// <summary>The version of the match consent text (<c>ContactRequests:MatchConsentVersion</c>, default 1); Main refuses a version it does not know.</summary>
    public const int ConsentVersion = 1;

    /// <summary>The name of the consent checkbox in the form (read from the posted form by the page).</summary>
    public const string ConsentFieldName = "consent";

    /// <summary>The query names of the redirect after a confirmation: the counterpart just confirmed, and the one confirmed before.</summary>
    public const string ConfirmedQuery = "confirmed";

    public const string AlreadyQuery = "already";

    /// <summary>The field name of the consent in the error map.</summary>
    public const string ConsentField = "consent";

    private static bool OwnIsLost(string? counterpartType) => counterpartType == "Found";

    /// <summary>The other person, by the type of the counterpart listing: the finder of a Found listing, the owner of a Lost one.</summary>
    public static string Other(string? counterpartType) => ContactTexts.Role(counterpartType);

    /// <summary>The summary of the confirm control: "This is my pet" for an own Lost listing, "This is the pet I found" for a Found one.</summary>
    public static string Summary(string? counterpartType) => OwnIsLost(counterpartType) ? "This is my pet" : "This is the pet I found";

    public static string SendAgainSummary => "Send again";

    public const string Send = "Send";

    /// <summary>"I agree to share my e-mail address if the finder accepts" (own Lost) / "... if the owner accepts" (own Found).</summary>
    public static string ConsentLabel(string? counterpartType) => $"I agree to share my e-mail address if the {Other(counterpartType)} accepts";

    public static string Hint(string? ownTitle) =>
        string.IsNullOrWhiteSpace(ownTitle)
            ? "Only your e-mail address is shared, and only if they accept. Your listing is shown to them."
            : $"Only your e-mail address is shared, and only if they accept. Your listing \"{ownTitle}\" is shown to them.";

    public static string ConsentRequired(string? counterpartType) => $"Please agree to share your e-mail if the {Other(counterpartType)} accepts.";

    public const string ConsentChanged = "The agreement text has changed. Please reload the page and try again.";

    // The states of a card.
    public static string ConfirmedOn(string? counterpartType, DateTimeOffset at) =>
        OwnIsLost(counterpartType)
            ? $"You said this is your pet on {ContactTexts.Date(at)}."
            : $"You said this is the pet you found on {ContactTexts.Date(at)}.";

    public const string NoAnswerOrNotAccepted = "No answer yet or not accepted.";

    public const string AlreadyAsked = "You already asked to share e-mails.";

    public static string TryAgainAfter(DateTimeOffset? availableAgainAt) =>
        availableAgainAt is { } time ? $"Try again after {ContactTexts.Time(time)}." : "Try again a little later.";

    public const string Exchanged = "E-mail addresses were exchanged.";

    public const string Received = "The other person already marked this as a match.";

    public const string AnswerTheirRequest = "Answer their request";

    // The messages after the form (the live region and the refusals).
    public static string Sent(string? counterpartType) => $"Sent. The {Other(counterpartType)} has 7 days to answer.";

    public static string AlreadyConfirmed(DateTimeOffset? at) =>
        at is { } time ? $"You already confirmed this on {ContactTexts.Date(time)}." : "You already confirmed this.";

    public const string NoLongerAvailable = "This match is no longer available.";

    public const string DismissedFirst = "You hid this match as \"Not the same animal\". Undo that first.";

    public const string ConfirmedCannotHide = "You already said this is a match, so it cannot be hidden.";

    public const string RequestReceivedMessage = "The other person already marked this as a match. Answer their request instead.";

    public const string PendingRequestOpen = "You already have an open request for this listing.";

    public const string ErrorSummaryHeading = "Please check the form";

    public static string RequestLink(Guid requestId) => $"/my/contact-requests/{requestId:D}";

    public static string ConfirmFormName(Guid counterpart) => string.Create(CultureInfo.InvariantCulture, $"confirm-match-{counterpart:N}");
}
